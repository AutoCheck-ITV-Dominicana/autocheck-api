using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCheck.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDominicanVehicleCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Active",
                schema: "autocheck",
                table: "CatalogItem",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<long>(
                name: "FleetCount",
                schema: "autocheck",
                table: "CatalogItem",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SearchName",
                schema: "autocheck",
                table: "CatalogItem",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                schema: "autocheck",
                table: "CatalogItem",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SourceDate",
                schema: "autocheck",
                table: "CatalogItem",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CatalogRequest",
                schema: "autocheck",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    SearchName = table.Column<string>(type: "text", nullable: false),
                    BrandId = table.Column<Guid>(type: "uuid", nullable: true),
                    BrandName = table.Column<string>(type: "text", nullable: true),
                    BrandKey = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: true),
                    CatalogItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogRequest", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CatalogRequest_CatalogItem_BrandId",
                        column: x => x.BrandId,
                        principalSchema: "autocheck",
                        principalTable: "CatalogItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CatalogRequest_CatalogItem_CatalogItemId",
                        column: x => x.CatalogItemId,
                        principalSchema: "autocheck",
                        principalTable: "CatalogItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CatalogRequest_UserAccount_OwnerId",
                        column: x => x.OwnerId,
                        principalSchema: "autocheck",
                        principalTable: "UserAccount",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                UPDATE autocheck."CatalogItem"
                SET "SearchName" = lower(translate(regexp_replace(btrim("Name"), '[[:space:]]+', ' ', 'g'),
                    'ÁÉÍÓÚÜÑáéíóúüñ', 'AEIOUUNaeiouun'))
                WHERE "Type" IN ('marcas', 'modelos', 'colores');

                REVOKE INSERT, UPDATE, DELETE ON autocheck."CatalogItem" FROM PUBLIC;
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'autocheck_api') THEN
                        REVOKE INSERT, UPDATE, DELETE ON autocheck."CatalogItem" FROM autocheck_api;
                        REVOKE UPDATE, DELETE ON autocheck."CatalogRequest" FROM autocheck_api;
                        GRANT SELECT, INSERT ON autocheck."CatalogRequest" TO autocheck_api;
                    END IF;
                END $$;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CatalogItem_Type_ParentId_SearchName",
                schema: "autocheck",
                table: "CatalogItem",
                columns: new[] { "Type", "ParentId", "SearchName" },
                unique: true,
                filter: "\"SearchName\" IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_CatalogRequest_BrandId",
                schema: "autocheck",
                table: "CatalogRequest",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogRequest_CatalogItemId",
                schema: "autocheck",
                table: "CatalogRequest",
                column: "CatalogItemId");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogRequest_OwnerId_CreatedAt_Id",
                schema: "autocheck",
                table: "CatalogRequest",
                columns: new[] { "OwnerId", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogRequest_OwnerId_Type_SearchName_BrandKey",
                schema: "autocheck",
                table: "CatalogRequest",
                columns: new[] { "OwnerId", "Type", "SearchName", "BrandKey" },
                unique: true,
                filter: "\"Status\" = 'PENDIENTE'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM autocheck."CatalogRequest") OR
                        EXISTS (SELECT 1 FROM autocheck."CatalogItem" WHERE "Source" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Preserve catalog and request history. Apply a corrective migration.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(name: "CatalogRequest", schema: "autocheck");
            migrationBuilder.DropIndex(name: "IX_CatalogItem_Type_ParentId_SearchName", schema: "autocheck", table: "CatalogItem");
            foreach (var column in new[] { "Active", "FleetCount", "SearchName", "Source", "SourceDate" })
            {
                migrationBuilder.DropColumn(name: column, schema: "autocheck", table: "CatalogItem");
            }
        }
    }
}
