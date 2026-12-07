using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Ordering.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Customer ids are UUIDs now (T07). Postgres needs USING to convert existing values.
            migrationBuilder.Sql("ALTER TABLE ordering.orders ALTER COLUMN customer_id TYPE uuid USING customer_id::uuid;");

            migrationBuilder.AddColumn<int>(
                name: "number",
                schema: "ordering",
                table: "orders",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "line_id",
                schema: "ordering",
                table: "order_item",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "number",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "line_id",
                schema: "ordering",
                table: "order_item");

            migrationBuilder.AlterColumn<string>(
                name: "customer_id",
                schema: "ordering",
                table: "orders",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
