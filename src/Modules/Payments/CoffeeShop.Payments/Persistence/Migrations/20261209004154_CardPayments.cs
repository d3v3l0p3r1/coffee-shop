using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CardPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The scaffold's rows (one fake charge per order, never deployed) do not fit the new model: start empty.
            migrationBuilder.Sql("TRUNCATE TABLE payments.payments;");

            migrationBuilder.DropIndex(
                name: "ix_payments_order_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.RenameColumn(
                name: "provider_reference",
                schema: "payments",
                table: "payments",
                newName: "psp_reference");

            migrationBuilder.RenameColumn(
                name: "amount",
                schema: "payments",
                table: "payments",
                newName: "tip_amount");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                schema: "payments",
                table: "payments",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "failure_reason",
                schema: "payments",
                table: "payments",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "currency",
                schema: "payments",
                table: "payments",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)",
                oldMaxLength: 3);

            migrationBuilder.AddColumn<decimal>(
                name: "amount_collected",
                schema: "payments",
                table: "payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "amount_due",
                schema: "payments",
                table: "payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "card_brand",
                schema: "payments",
                table: "payments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "card_last4",
                schema: "payments",
                table: "payments",
                type: "character(4)",
                fixedLength: true,
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "cash_tendered",
                schema: "payments",
                table: "payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "change_given",
                schema: "payments",
                table: "payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "completed_at",
                schema: "payments",
                table: "payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "drawer_session_id",
                schema: "payments",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "method",
                schema: "payments",
                table: "payments",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "psp_reader_id",
                schema: "payments",
                table: "payments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "rounding_adjustment",
                schema: "payments",
                table: "payments",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "staff_id",
                schema: "payments",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "terminal_id",
                schema: "payments",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "payments",
                table: "payments",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    actor_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    approved_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    entity = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "order_snapshots",
                schema: "payments",
                columns: table => new
                {
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<int>(type: "integer", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    consumption_mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lines = table.Column<string>(type: "jsonb", nullable: false),
                    subtotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    taxable_subtotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    exempt_subtotal = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    tax_rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    tax_total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_snapshots", x => x.order_id);
                });

            migrationBuilder.CreateTable(
                name: "psp_webhook_events",
                schema: "payments",
                columns: table => new
                {
                    event_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_psp_webhook_events", x => x.event_id);
                });

            migrationBuilder.CreateTable(
                name: "store_replicas",
                schema: "payments",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    business_day_starts_at = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_replicas", x => x.store_id);
                });

            migrationBuilder.CreateTable(
                name: "terminals",
                schema: "payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    psp_reader_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    paired_device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_terminals", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payments_order_id",
                schema: "payments",
                table: "payments",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_order_id1",
                schema: "payments",
                table: "payments",
                column: "order_id",
                unique: true,
                filter: "status IN ('Initiated', 'Processing', 'Succeeded')");

            migrationBuilder.CreateIndex(
                name: "ix_payments_psp_reference",
                schema: "payments",
                table: "payments",
                column: "psp_reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_status_created_at",
                schema: "payments",
                table: "payments",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_entity_entity_id",
                schema: "payments",
                table: "audit_log",
                columns: new[] { "entity", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_store_id_at",
                schema: "payments",
                table: "audit_log",
                columns: new[] { "store_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_terminals_psp_reader_id",
                schema: "payments",
                table: "terminals",
                column: "psp_reader_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "order_snapshots",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "psp_webhook_events",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "store_replicas",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "terminals",
                schema: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_order_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_order_id1",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_psp_reference",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_status_created_at",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "amount_collected",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "amount_due",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "card_brand",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "card_last4",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "cash_tendered",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "change_given",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "completed_at",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "drawer_session_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "method",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "psp_reader_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "rounding_adjustment",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "staff_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "terminal_id",
                schema: "payments",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "payments",
                table: "payments");

            migrationBuilder.RenameColumn(
                name: "tip_amount",
                schema: "payments",
                table: "payments",
                newName: "amount");

            migrationBuilder.RenameColumn(
                name: "psp_reference",
                schema: "payments",
                table: "payments",
                newName: "provider_reference");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                schema: "payments",
                table: "payments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12);

            migrationBuilder.AlterColumn<string>(
                name: "failure_reason",
                schema: "payments",
                table: "payments",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(24)",
                oldMaxLength: 24,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "currency",
                schema: "payments",
                table: "payments",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character(3)",
                oldFixedLength: true,
                oldMaxLength: 3);

            migrationBuilder.CreateIndex(
                name: "ix_payments_order_id",
                schema: "payments",
                table: "payments",
                column: "order_id",
                unique: true);
        }
    }
}
