using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Receipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "staff_name",
                schema: "payments",
                table: "refunds",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "staff_name",
                schema: "payments",
                table: "payments",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "receipt_counters",
                schema: "payments",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    last_number = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receipt_counters", x => new { x.store_id, x.year });
                });

            migrationBuilder.CreateTable(
                name: "receipts",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    refund_id = table.Column<Guid>(type: "uuid", nullable: true),
                    receipt_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    document = table.Column<string>(type: "jsonb", nullable: false),
                    pdf_blob_path = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    delivered_via = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receipts", x => x.id);
                    table.ForeignKey(
                        name: "fk_receipts_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "payments",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_receipts_created_at",
                schema: "payments",
                table: "receipts",
                column: "created_at",
                filter: "pdf_blob_path IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_receipts_order_id",
                schema: "payments",
                table: "receipts",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_receipts_payment_id",
                schema: "payments",
                table: "receipts",
                column: "payment_id",
                unique: true,
                filter: "kind = 'Sale'");

            migrationBuilder.CreateIndex(
                name: "ix_receipts_refund_id",
                schema: "payments",
                table: "receipts",
                column: "refund_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_receipts_store_id_receipt_number",
                schema: "payments",
                table: "receipts",
                columns: new[] { "store_id", "receipt_number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "receipt_counters",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "receipts",
                schema: "payments");

            migrationBuilder.DropColumn(
                name: "staff_name",
                schema: "payments",
                table: "refunds");

            migrationBuilder.DropColumn(
                name: "staff_name",
                schema: "payments",
                table: "payments");
        }
    }
}
