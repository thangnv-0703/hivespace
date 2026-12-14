using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShopProvinceCode : Migration
    {
        /// <inheritdoc />
        /// <remarks>
        /// Renames the column and narrows it to the two-digit code (FEAT-011 §4.1). The type change fails on a database that
        /// still holds typed names: that is intended, BR-011-14 says reset and re-seed, no conversion.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "ck_shops_pickup_all_or_none", table: "shops");

            migrationBuilder.RenameColumn(name: "pickup_province", table: "shops", newName: "pickup_province_code");

            migrationBuilder.AlterColumn<string>(
                name: "pickup_province_code",
                table: "shops",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_shops_pickup_all_or_none",
                table: "shops",
                sql: "(pickup_contact_name is null) = (pickup_phone is null) and (pickup_contact_name is null) = (pickup_province_code is null) and (pickup_contact_name is null) = (pickup_district is null) and (pickup_contact_name is null) = (pickup_ward is null) and (pickup_contact_name is null) = (pickup_street is null)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_shops_pickup_province_code",
                table: "shops",
                sql: "pickup_province_code ~ '^[0-9]{2}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "ck_shops_pickup_all_or_none", table: "shops");
            migrationBuilder.DropCheckConstraint(name: "ck_shops_pickup_province_code", table: "shops");

            migrationBuilder.AlterColumn<string>(
                name: "pickup_province_code",
                table: "shops",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2)",
                oldMaxLength: 2,
                oldNullable: true);

            migrationBuilder.RenameColumn(name: "pickup_province_code", table: "shops", newName: "pickup_province");

            migrationBuilder.AddCheckConstraint(
                name: "ck_shops_pickup_all_or_none",
                table: "shops",
                sql: "(pickup_contact_name is null) = (pickup_phone is null) and (pickup_contact_name is null) = (pickup_province is null) and (pickup_contact_name is null) = (pickup_district is null) and (pickup_contact_name is null) = (pickup_ward is null) and (pickup_contact_name is null) = (pickup_street is null)");
        }
    }
}
