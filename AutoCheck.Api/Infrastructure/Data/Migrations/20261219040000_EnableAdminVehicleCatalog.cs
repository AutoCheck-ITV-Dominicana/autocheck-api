// AutoCheck / INTEC | SRS 1.1 | Source history: Git.

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AutoCheck.Api.Infrastructure.Data.Migrations;

[DbContext(typeof(AutoCheckDb))]
[Migration("20261219040000_EnableAdminVehicleCatalog")]
public sealed class EnableAdminVehicleCatalog : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION autocheck.create_vehicle_catalog_entry(
            p_id uuid, p_kind text, p_name text, p_key text, p_brand uuid, p_reviewed_at timestamptz,
            p_actor uuid, p_session uuid, p_correlation text, p_ip inet)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = '' AS $catalog$
        DECLARE brand_key text; global_admin boolean;
        BEGIN
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('user:' || p_actor::text, 0));
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('vehicle-catalog', 0));
            SELECT u."Role" = 'Administrador' AND u."CenterId" IS NULL INTO global_admin
            FROM autocheck."UserAccount" u
            JOIN autocheck."AppSession" s ON s."UserId" = u."Id"
            WHERE u."Id" = p_actor AND s."Id" = p_session
              AND u."Active" AND u."ArchivedAt" IS NULL AND NOT u."PasswordResetPending"
              AND NOT s."Revoked" AND s."SecurityVersion" = u."SessionVersion"
              AND p_reviewed_at - s."LastActivity" < interval '1 hour'
            FOR SHARE OF u, s;
            IF NOT FOUND THEN
                RETURN 'SESION_EXPIRADA';
            END IF;
            IF NOT global_admin THEN
                RETURN 'ACCESO_DENEGADO';
            END IF;
            IF p_kind IS NULL OR p_name IS NULL OR p_key IS NULL
                OR pg_catalog.char_length(p_name) NOT BETWEEN 1 AND 80
                OR pg_catalog.char_length(p_key) NOT BETWEEN 1 AND 160 THEN
                RETURN 'SOLICITUD_INVALIDA';
            END IF;
            IF p_kind = 'modelos' THEN
                SELECT "SearchName" INTO brand_key FROM autocheck."CatalogItem"
                WHERE "Id" = p_brand AND "Type" = 'marcas' AND "Active" FOR SHARE;
                IF NOT FOUND THEN
                    RETURN 'MARCA_INVALIDA';
                END IF;
            ELSIF p_kind NOT IN ('marcas', 'colores') OR p_brand IS NOT NULL THEN
                RETURN 'SOLICITUD_INVALIDA';
            END IF;

            INSERT INTO autocheck."CatalogItem" ("Id", "Type", "Name", "SearchName", "ParentId", "Active")
            VALUES (p_id, p_kind, p_name, p_key, p_brand, true)
            ON CONFLICT DO NOTHING;
            IF NOT FOUND THEN
                RETURN 'REGISTRO_DUPLICADO';
            END IF;

            IF p_kind IN ('modelos', 'colores') THEN
                UPDATE autocheck."CatalogRequest"
                SET "Status" = 'DISPONIBLE', "CatalogItemId" = p_id, "ReviewedAt" = p_reviewed_at, "Reason" = NULL
                WHERE "Status" = 'PENDIENTE' AND "Type" = p_kind AND "SearchName" = p_key
                  AND (p_kind = 'colores' OR "BrandId" = p_brand OR ("BrandId" IS NULL AND "BrandKey" = brand_key));
            END IF;
            INSERT INTO autocheck."AuditEvent" ("Id", "ActorId", "At", "Operation", "Entity", "Outcome", "Correlation", "After", "Ip")
            VALUES (pg_catalog.gen_random_uuid(), p_actor, p_reviewed_at, 'CREAR_ENTRADA_CATALOGO', p_id::text,
                    'CONFIRMADO', p_correlation, pg_catalog.jsonb_build_object('tipo', p_kind, 'nombre', p_name, 'padreId', p_brand), p_ip);
            RETURN 'CREADO';
        END;
        $catalog$;

        REVOKE ALL ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz, uuid, uuid, text, inet) FROM PUBLIC;
        DO $grant$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'anon') THEN
                REVOKE ALL ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz, uuid, uuid, text, inet) FROM anon;
            END IF;
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'authenticated') THEN
                REVOKE ALL ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz, uuid, uuid, text, inet) FROM authenticated;
            END IF;
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'autocheck_api') THEN
                GRANT EXECUTE ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz, uuid, uuid, text, inet) TO autocheck_api;
            END IF;
        END;
        $grant$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz, uuid, uuid, text, inet);
        """);
}
