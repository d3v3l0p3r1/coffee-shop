using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreCodeAndPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "code",
                schema: "catalog",
                table: "stores",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "phone",
                schema: "catalog",
                table: "stores",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "code",
                schema: "catalog",
                table: "stores");

            migrationBuilder.DropColumn(
                name: "phone",
                schema: "catalog",
                table: "stores");
        }
    }
}
