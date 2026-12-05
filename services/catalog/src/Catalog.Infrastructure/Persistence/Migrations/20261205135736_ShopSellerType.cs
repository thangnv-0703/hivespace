using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Catalog.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShopSellerType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SellerType",
                table: "shop_snapshots",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_shop_snapshots_SellerType",
                table: "shop_snapshots",
                sql: "\"SellerType\" IN ('individual', 'business')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_shop_snapshots_SellerType",
                table: "shop_snapshots");

            migrationBuilder.DropColumn(
                name: "SellerType",
                table: "shop_snapshots");
        }
    }
}
