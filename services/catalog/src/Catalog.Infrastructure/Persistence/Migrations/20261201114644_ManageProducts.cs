using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ManageProducts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_variants_ProductId_Position",
                table: "variants");

            migrationBuilder.DropCheckConstraint(
                name: "CK_products_Status",
                table: "products");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "variants",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LastEditKey",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_variants_ProductId_Position",
                table: "variants",
                columns: new[] { "ProductId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_products_ShopId_UpdatedAt",
                table: "products",
                columns: new[] { "ShopId", "UpdatedAt", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.AddCheckConstraint(
                name: "CK_products_Status",
                table: "products",
                sql: "\"Status\" IN ('active', 'inactive')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_variants_ProductId_Position",
                table: "variants");

            migrationBuilder.DropIndex(
                name: "IX_products_ShopId_UpdatedAt",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_products_Status",
                table: "products");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "variants");

            migrationBuilder.DropColumn(
                name: "LastEditKey",
                table: "products");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:unaccent", ",,");

            // AlterDatabase does not drop an extension (design §4.1).
            migrationBuilder.Sql("DROP EXTENSION IF EXISTS unaccent");

            migrationBuilder.CreateIndex(
                name: "IX_variants_ProductId_Position",
                table: "variants",
                columns: new[] { "ProductId", "Position" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_products_Status",
                table: "products",
                sql: "\"Status\" IN ('active')");
        }
    }
}
