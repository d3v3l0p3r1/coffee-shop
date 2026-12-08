using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Stores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stores",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address_line1 = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    state = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    tax_jurisdiction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    certificate_of_authority = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    receipt_footer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    cash_max_bill = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    cash_rounding_increment = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    business_day_starts_at = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    opening_hours = table.Column<string>(type: "jsonb", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stores", x => x.id);
                    table.CheckConstraint("ck_stores_cash_max_bill", "cash_max_bill > 0");
                    table.CheckConstraint("ck_stores_cash_rounding_increment", "cash_rounding_increment > 0 AND cash_rounding_increment <= 1");
                });

            migrationBuilder.CreateTable(
                name: "store_tax_rates",
                schema: "catalog",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,5)", precision: 7, scale: 5, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_tax_rates", x => new { x.store_id, x.effective_from });
                    table.CheckConstraint("ck_store_tax_rates_rate", "rate >= 0 AND rate < 1");
                    table.ForeignKey(
                        name: "fk_store_tax_rates_stores_store_id",
                        column: x => x.store_id,
                        principalSchema: "catalog",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "store_tax_rules",
                schema: "catalog",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    consumption_mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    taxable = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_tax_rules", x => new { x.store_id, x.tax_category, x.consumption_mode });
                    table.ForeignKey(
                        name: "fk_store_tax_rules_stores_store_id",
                        column: x => x.store_id,
                        principalSchema: "catalog",
                        principalTable: "stores",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "store_tax_rates",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "store_tax_rules",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "stores",
                schema: "catalog");
        }
    }
}
