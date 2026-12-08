using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CoffeeShop.Ordering.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrderLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_item",
                schema: "ordering");

            migrationBuilder.DropIndex(
                name: "ix_orders_store_id_status",
                schema: "ordering",
                table: "orders");

            migrationBuilder.RenameColumn(
                name: "number",
                schema: "ordering",
                table: "orders",
                newName: "order_number");

            migrationBuilder.AlterColumn<string>(
                name: "currency",
                schema: "ordering",
                table: "orders",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)",
                oldMaxLength: 3);

            migrationBuilder.AlterColumn<string>(
                name: "cancel_reason",
                schema: "ordering",
                table: "orders",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by_staff_id",
                schema: "ordering",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "business_date",
                schema: "ordering",
                table: "orders",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cancelled_at",
                schema: "ordering",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cash_rounding_increment",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "channel",
                schema: "ordering",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "completed_at",
                schema: "ordering",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "consumption_mode",
                schema: "ordering",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "created_by_staff_id",
                schema: "ordering",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "discount_total",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "exempt_subtotal",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "in_progress_at",
                schema: "ordering",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "paid_at",
                schema: "ordering",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "price_source",
                schema: "ordering",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Server");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "recorded_at",
                schema: "ordering",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "request_hash",
                schema: "ordering",
                table: "orders",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "subtotal",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tax_rate",
                schema: "ordering",
                table: "orders",
                type: "numeric(7,5)",
                precision: 7,
                scale: 5,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tax_total",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "taxable_subtotal",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ticket_label",
                schema: "ordering",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "total",
                schema: "ordering",
                table: "orders",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "ordering",
                table: "orders",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "menu_item_replicas",
                schema: "ordering",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    is_available = table.Column<bool>(type: "boolean", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_item_replicas", x => new { x.store_id, x.menu_item_id });
                });

            migrationBuilder.CreateTable(
                name: "order_lines",
                schema: "ordering",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    size_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    modifiers = table.Column<string>(type: "jsonb", nullable: false),
                    line_discount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    tax_category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    taxable = table.Column<bool>(type: "boolean", nullable: false),
                    combo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    station = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_lines", x => new { x.order_id, x.id });
                    table.ForeignKey(
                        name: "fk_order_lines_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ordering",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "order_number_counters",
                schema: "ordering",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    last_number = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_number_counters", x => new { x.store_id, x.business_date });
                });

            migrationBuilder.CreateTable(
                name: "order_payments",
                schema: "ordering",
                columns: table => new
                {
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_payments", x => x.payment_id);
                    table.ForeignKey(
                        name: "fk_order_payments_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ordering",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "store_replicas",
                schema: "ordering",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_replicas", x => x.store_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_status_created_at",
                schema: "ordering",
                table: "orders",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_store_id_business_date_order_number",
                schema: "ordering",
                table: "orders",
                columns: new[] { "store_id", "business_date", "order_number" });

            migrationBuilder.CreateIndex(
                name: "ix_order_payments_order_id",
                schema: "ordering",
                table: "order_payments",
                column: "order_id");

            // Scaffold orders (T13) use the old status names; map them so they still load.
            migrationBuilder.Sql("""
                UPDATE ordering.orders SET status = CASE status
                    WHEN 'Placed' THEN 'Pending' WHEN 'Preparing' THEN 'InProgress' WHEN 'Ready' THEN 'Completed' ELSE status END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "menu_item_replicas",
                schema: "ordering");

            migrationBuilder.DropTable(
                name: "order_lines",
                schema: "ordering");

            migrationBuilder.DropTable(
                name: "order_number_counters",
                schema: "ordering");

            migrationBuilder.DropTable(
                name: "order_payments",
                schema: "ordering");

            migrationBuilder.DropTable(
                name: "store_replicas",
                schema: "ordering");

            migrationBuilder.DropIndex(
                name: "ix_orders_status_created_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ix_orders_store_id_business_date_order_number",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "approved_by_staff_id",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "business_date",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "cancelled_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "cash_rounding_increment",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "channel",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "completed_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "consumption_mode",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "created_by_staff_id",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "discount_total",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "exempt_subtotal",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "in_progress_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "paid_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "price_source",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "recorded_at",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "request_hash",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "subtotal",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "tax_rate",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "tax_total",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "taxable_subtotal",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "ticket_label",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "total",
                schema: "ordering",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "ordering",
                table: "orders");

            migrationBuilder.RenameColumn(
                name: "order_number",
                schema: "ordering",
                table: "orders",
                newName: "number");

            migrationBuilder.AlterColumn<string>(
                name: "currency",
                schema: "ordering",
                table: "orders",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character(3)",
                oldFixedLength: true,
                oldMaxLength: 3);

            migrationBuilder.AlterColumn<string>(
                name: "cancel_reason",
                schema: "ordering",
                table: "orders",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.CreateTable(
                name: "order_item",
                schema: "ordering",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    size = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_item", x => new { x.order_id, x.id });
                    table.ForeignKey(
                        name: "fk_order_item_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "ordering",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_orders_store_id_status",
                schema: "ordering",
                table: "orders",
                columns: new[] { "store_id", "status" });
        }
    }
}
