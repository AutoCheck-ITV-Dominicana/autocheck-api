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
            p_id uuid, p_kind text, p_name text, p_key text, p_brand uuid, p_reviewed_at timestamptz)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = '' AS $catalog$
        DECLARE brand_key text;
        BEGIN
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended('vehicle-catalog', 0));
            IF p_kind = 'modelos' THEN
                SELECT "SearchName" INTO brand_key FROM autocheck."CatalogItem"
                WHERE "Id" = p_brand AND "Type" = 'marcas' AND "Active";
                IF NOT FOUND THEN
                    RETURN false;
                END IF;
            ELSIF p_kind NOT IN ('marcas', 'colores') OR p_brand IS NOT NULL THEN
                RETURN false;
            END IF;

            INSERT INTO autocheck."CatalogItem" ("Id", "Type", "Name", "SearchName", "ParentId", "Active")
            VALUES (p_id, p_kind, p_name, p_key, p_brand, true)
            ON CONFLICT ("Type", "ParentId", "SearchName") WHERE "SearchName" IS NOT NULL DO NOTHING;
            IF NOT FOUND THEN
                RETURN false;
            END IF;

            IF p_kind IN ('modelos', 'colores') THEN
                UPDATE autocheck."CatalogRequest"
                SET "Status" = 'DISPONIBLE', "CatalogItemId" = p_id, "ReviewedAt" = p_reviewed_at, "Reason" = NULL
                WHERE "Status" = 'PENDIENTE' AND "Type" = p_kind AND "SearchName" = p_key
                  AND (p_kind = 'colores' OR "BrandId" = p_brand OR ("BrandId" IS NULL AND "BrandKey" = brand_key));
            END IF;
            RETURN true;
        END;
        $catalog$;

        REVOKE ALL ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz) FROM PUBLIC;
        DO $grant$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'autocheck_api') THEN
                GRANT EXECUTE ON FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz) TO autocheck_api;
            END IF;
        END;
        $grant$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION autocheck.create_vehicle_catalog_entry(uuid, text, text, text, uuid, timestamptz);
        """);
}
