"""Publish approved vehicle catalog CSV rows with the PostgreSQL maintenance role."""
import argparse
import csv
from datetime import date
import hashlib
from io import StringIO
import os
from pathlib import Path
import unicodedata
from urllib.parse import urlsplit
from uuid import UUID, uuid4

import psycopg
from psycopg.rows import dict_row

TYPES = {"marcas", "modelos", "colores"}


def normalize(name):
    decomposed = unicodedata.normalize("NFD", name)
    plain = "".join(c for c in decomposed if unicodedata.category(c) != "Mn")
    return " ".join(plain.lower().split())


def load_batch(path):
    payload = path.read_bytes()
    rows = []
    keys = set()
    for row in csv.DictReader(StringIO(payload.decode("utf-8-sig"))):
        kind, name, brand = (row[key].strip() for key in ("tipo", "nombre", "marca"))
        key = (kind, normalize(brand), normalize(name))
        if kind not in TYPES or not 1 <= len(name) <= 80 or (kind == "modelos") != bool(brand) or key in keys:
            raise ValueError(f"Fila inválida o repetida: {key}")
        if row["activo"] not in {"true", "false"}:
            raise ValueError(f"Estado inválido: {key}")
        source = urlsplit(row["fuente"])
        if source.scheme != "https" or not source.netloc:
            raise ValueError(f"Fuente inválida: {key}")
        cars = int(row["auto"]) if row["auto"] else None
        jeeps = int(row["jeep"]) if row["jeep"] else None
        counts = [count for count in (cars, jeeps) if count is not None]
        cutoff = date.fromisoformat(row["corte"]) if row["corte"] else None
        if counts and (kind == "modelos" or cutoff is None or min(counts) < 0):
            raise ValueError(f"Conteo inválido: {key}")
        rows.append((kind, name, key[1], key[2], row["activo"] == "true", sum(counts) if counts else None,
                     row["fuente"], cutoff, cars, jeeps))
        keys.add(key)
    if not rows:
        raise ValueError("El lote está vacío.")
    return sorted(rows, key=lambda row: row[0] == "modelos"), hashlib.sha256(payload).hexdigest()


def audit(db, operation, entity, outcome, correlation):
    db.execute("""INSERT INTO autocheck."AuditEvent" ("Id","At","Operation","Entity","Outcome","Correlation")
                  VALUES (%s,now(),%s,%s,%s,%s)""", (uuid4(), operation, str(entity), outcome, correlation))


def resolve(db, request, option, reason, correlation):
    status = "DISPONIBLE" if option else "RECHAZADA"
    db.execute("""UPDATE autocheck."CatalogRequest" SET "Status"=%s,"CatalogItemId"=%s,"Reason"=%s,
                  "ReviewedAt"=now() WHERE "Id"=%s""", (status, option, reason, request))
    audit(db, "REVISAR_CATALOGO", request, status, correlation)


def publish(db, batch):
    rows, version = load_batch(batch)
    changed = 0
    for kind, name, brand_key, name_key, active, total, source, cutoff, cars, jeeps in rows:
        parent_id = None
        if kind == "modelos":
            brand = db.execute("""SELECT "Id","Active" FROM autocheck."CatalogItem"
                                  WHERE "Type"='marcas' AND "SearchName"=%s""", (brand_key,)).fetchone()
            if not brand or (active and not brand["Active"]):
                raise ValueError(f"Marca inexistente o inactiva: {brand_key}")
            parent_id = brand["Id"]
        changed += db.execute("""
            INSERT INTO autocheck."CatalogItem" AS existing
                ("Id","Type","Name","ParentId","SearchName","Active","FleetCount","Source","SourceDate","FleetAutos","FleetJeeps","SourceBatch")
            VALUES (%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s,%s)
            ON CONFLICT ("Type","ParentId","SearchName") WHERE "SearchName" IS NOT NULL
            DO UPDATE SET "Name"=excluded."Name", "Active"=excluded."Active", "FleetCount"=excluded."FleetCount",
                          "Source"=excluded."Source", "SourceDate"=excluded."SourceDate", "SourceBatch"=excluded."SourceBatch",
                          "FleetAutos"=excluded."FleetAutos", "FleetJeeps"=excluded."FleetJeeps"
            WHERE (existing."Name",existing."Active",existing."FleetCount",existing."Source",existing."SourceDate",existing."FleetAutos",existing."FleetJeeps")
            IS DISTINCT FROM (excluded."Name",excluded."Active",excluded."FleetCount",excluded."Source",excluded."SourceDate",excluded."FleetAutos",excluded."FleetJeeps")
            """, (uuid4(), kind, name, parent_id, name_key, active, total, source, cutoff, cars, jeeps, version)).rowcount
    resolved = db.execute("""
        SELECT request."Id", item."Id" AS option
        FROM autocheck."CatalogRequest" request
        JOIN autocheck."CatalogItem" item
          ON item."Type"=request."Type" AND item."SearchName"=request."SearchName" AND item."Active"
        LEFT JOIN autocheck."CatalogItem" brand ON brand."Id"=item."ParentId"
        WHERE request."Status"='PENDIENTE' AND
          (item."Type"='colores' OR (brand."Active" AND
           (brand."Id"=request."BrandId" OR (request."BrandId" IS NULL AND brand."SearchName"=request."BrandKey"))))
        """).fetchall()
    for row in resolved:
        resolve(db, row["Id"], row["option"], None, version)
    if changed or resolved:
        audit(db, "PUBLICAR_CATALOGO", batch.name, "CONFIRMADO", version)
    return f"{len(rows)} filas revisadas, {changed} cambios, {len(resolved)} solicitudes vinculadas, lote {version}"


REVIEWABLE = """("Status"='PENDIENTE' OR ("Status"='DISPONIBLE' AND NOT EXISTS (
    SELECT 1 FROM autocheck."CatalogItem" item
    WHERE item."Id"=request."CatalogItemId" AND item."Active" AND
          (item."Type"<>'modelos' OR EXISTS (
              SELECT 1 FROM autocheck."CatalogItem" brand WHERE brand."Id"=item."ParentId" AND brand."Active"
          ))
)))"""


def review(db, request_id, option, reason):
    request = db.execute(f'SELECT * FROM autocheck."CatalogRequest" request WHERE "Id"=%s AND {REVIEWABLE}',
                         (request_id,)).fetchone()
    if not request:
        raise ValueError("La solicitud pendiente no existe.")
    if option:
        item = db.execute("""
            SELECT item."Type", brand."Id" AS brand_id, brand."SearchName" AS brand_key
            FROM autocheck."CatalogItem" item
            LEFT JOIN autocheck."CatalogItem" brand ON brand."Id"=item."ParentId" AND brand."Active"
            WHERE item."Id"=%s AND item."Active"
            """, (option,)).fetchone()
        expected_brand = request["BrandId"] or request["BrandKey"]
        if not item or item["Type"] != request["Type"] or (
            item["Type"] == "modelos" and expected_brand not in (item["brand_id"], item["brand_key"])
        ):
            raise ValueError("La opción debe estar activa y corresponder al tipo y marca solicitados.")
    resolve(db, request_id, option, reason, str(uuid4()))
    return f"Solicitud {request_id} revisada"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--lote", type=Path)
    action.add_argument("--pendientes", action="store_true")
    action.add_argument("--solicitud", type=UUID)
    parser.add_argument("--opcion", type=UUID)
    parser.add_argument("--rechazar")
    parser.add_argument("--aplicar", action="store_true")
    args = parser.parse_args()
    reason = args.rechazar.strip() if args.rechazar is not None else None
    if args.solicitud and (bool(args.opcion) == bool(reason) or (reason and len(reason) > 200)):
        parser.error("Indica --opcion o --rechazar con un motivo de hasta 200 caracteres.")
    if not args.solicitud and (args.opcion or args.rechazar is not None):
        parser.error("--opcion y --rechazar requieren --solicitud.")

    with psycopg.connect(os.environ["AUTOCHECK_CATALOGO_DSN"], row_factory=dict_row) as db:
        if args.pendientes:
            rows = db.execute(f"""SELECT "Id","Type","Name","BrandName","CreatedAt"
                                  FROM autocheck."CatalogRequest" request WHERE {REVIEWABLE}
                                  ORDER BY "CreatedAt", "Id" """)
            for row in rows:
                print(row["Id"], row["Type"], row["BrandName"] or "", row["Name"], row["CreatedAt"], sep=" | ")
            return
        db.execute("SELECT pg_advisory_xact_lock(hashtextextended(%s, 0))", ("vehicle-catalog",))
        summary = publish(db, args.lote) if args.lote else review(db, args.solicitud, args.opcion, reason)
        if not args.aplicar:
            db.rollback()
        print(("Aplicado: " if args.aplicar else "Simulación: ") + summary)


if __name__ == "__main__":
    main()
