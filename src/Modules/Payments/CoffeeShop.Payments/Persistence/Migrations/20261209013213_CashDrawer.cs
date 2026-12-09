using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CashDrawer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "cash_max_bill",
                schema: "payments",
                table: "store_replicas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 100.00m);

            migrationBuilder.AddColumn<decimal>(
                name: "cash_rounding_increment",
                schema: "payments",
                table: "store_replicas",
                type: "numeric(4,2)",
                precision: 4,
                scale: 2,
                nullable: false,
                defaultValue: 0.05m);

            // Replicas written before T24 keep the cash rules in the stored event.
            migrationBuilder.Sql("""
                UPDATE payments.store_replicas
                SET cash_rounding_increment = (payload->>'cashRoundingIncrement')::numeric,
                    cash_max_bill = (payload->>'cashMaxBill')::numeric
                WHERE payload ? 'cashRoundingIncrement' AND payload ? 'cashMaxBill';
                """);

            migrationBuilder.CreateTable(
                name: "drawer_sessions",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    opened_by_staff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    opening_float = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by_staff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    counted_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    expected_amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    variance = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_drawer_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "cash_movements",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    drawer_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    staff_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_movements", x => x.id);
                    table.ForeignKey(
                        name: "fk_cash_movements_drawer_sessions_drawer_session_id",
                        column: x => x.drawer_session_id,
                        principalSchema: "payments",
                        principalTable: "drawer_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_drawer_session_id",
                schema: "payments",
                table: "cash_movements",
                column: "drawer_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_drawer_sessions_opened_at",
                schema: "payments",
                table: "drawer_sessions",
                column: "opened_at");

            migrationBuilder.CreateIndex(
                name: "ix_drawer_sessions_store_id_device_id",
                schema: "payments",
                table: "drawer_sessions",
                columns: new[] { "store_id", "device_id" },
                unique: true,
                filter: "closed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cash_movements",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "drawer_sessions",
                schema: "payments");

            migrationBuilder.DropColumn(
                name: "cash_max_bill",
                schema: "payments",
                table: "store_replicas");

            migrationBuilder.DropColumn(
                name: "cash_rounding_increment",
                schema: "payments",
                table: "store_replicas");
        }
    }
}
