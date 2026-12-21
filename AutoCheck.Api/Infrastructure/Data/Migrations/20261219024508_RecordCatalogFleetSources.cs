using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCheck.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class RecordCatalogFleetSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "FleetAutos",
                schema: "autocheck",
                table: "CatalogItem",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FleetJeeps",
                schema: "autocheck",
                table: "CatalogItem",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceBatch",
                schema: "autocheck",
                table: "CatalogItem",
                type: "text",
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM autocheck."CatalogItem" WHERE "SourceBatch" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Published catalog provenance requires a corrective migration.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "FleetAutos",
                schema: "autocheck",
                table: "CatalogItem");

            migrationBuilder.DropColumn(
                name: "FleetJeeps",
                schema: "autocheck",
                table: "CatalogItem");

            migrationBuilder.DropColumn(
                name: "SourceBatch",
                schema: "autocheck",
                table: "CatalogItem");
        }
    }
}
