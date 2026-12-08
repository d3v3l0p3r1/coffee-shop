using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CoffeeShop.Catalog.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Menu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "menu_item_size",
                schema: "catalog");

            // Scaffold menu rows (T13) have no store and no category; nothing is deployed yet, so they go.
            migrationBuilder.Sql("DELETE FROM catalog.menu_items;");

            migrationBuilder.DropColumn(
                name: "category",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "allergens",
                schema: "catalog",
                table: "menu_items",
                type: "text[]",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "availability_note",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "availability_reason",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "calories",
                schema: "catalog",
                table: "menu_items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "catalog",
                table: "menu_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                schema: "catalog",
                table: "menu_items",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "image_path",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_combo",
                schema: "catalog",
                table: "menu_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_deleted",
                schema: "catalog",
                table: "menu_items",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "station",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "store_id",
                schema: "catalog",
                table: "menu_items",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "tax_category",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                schema: "catalog",
                table: "menu_items",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "updated_by",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "catalog",
                table: "menu_items",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "categories",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "combo_components",
                schema: "catalog",
                columns: table => new
                {
                    combo_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    size_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_combo_components", x => new { x.combo_item_id, x.component_item_id });
                    table.CheckConstraint("ck_combo_components_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_combo_components_menu_items_combo_item_id",
                        column: x => x.combo_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_combo_components_menu_items_component_item_id",
                        column: x => x.component_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "depleted_ingredients",
                schema: "catalog",
                columns: table => new
                {
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ingredient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    depleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depleted_ingredients", x => new { x.store_id, x.ingredient_id });
                });

            migrationBuilder.CreateTable(
                name: "menu_item_sizes",
                schema: "catalog",
                columns: table => new
                {
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    size_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_item_sizes", x => new { x.menu_item_id, x.size_code });
                    table.ForeignKey(
                        name: "fk_menu_item_sizes_menu_items_menu_item_id",
                        column: x => x.menu_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modifier_groups",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    store_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    min_select = table.Column<int>(type: "integer", nullable: false),
                    max_select = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modifier_groups", x => x.id);
                    table.CheckConstraint("ck_modifier_groups_select", "min_select >= 0 AND min_select <= max_select");
                });

            migrationBuilder.CreateTable(
                name: "recipe_lines",
                schema: "catalog",
                columns: table => new
                {
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    size_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ingredient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    unit = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recipe_lines", x => new { x.menu_item_id, x.size_code, x.ingredient_id });
                    table.CheckConstraint("ck_recipe_lines_unit", "unit in ('g','ml','pcs')");
                    table.ForeignKey(
                        name: "fk_recipe_lines_menu_items_menu_item_id",
                        column: x => x.menu_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "menu_item_modifier_groups",
                schema: "catalog",
                columns: table => new
                {
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_item_modifier_groups", x => new { x.menu_item_id, x.group_id });
                    table.ForeignKey(
                        name: "fk_menu_item_modifier_groups_menu_items_menu_item_id",
                        column: x => x.menu_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_menu_item_modifier_groups_modifier_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "catalog",
                        principalTable: "modifier_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modifier_options",
                schema: "catalog",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    price_delta = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    allergens = table.Column<List<string>>(type: "text[]", nullable: false),
                    is_available = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modifier_options", x => x.id);
                    table.ForeignKey(
                        name: "fk_modifier_options_modifier_groups_group_id",
                        column: x => x.group_id,
                        principalSchema: "catalog",
                        principalTable: "modifier_groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modifier_effects",
                schema: "catalog",
                columns: table => new
                {
                    option_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ingredient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity_delta = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    replaces_ingredient_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modifier_effects", x => new { x.option_id, x.ingredient_id });
                    table.ForeignKey(
                        name: "fk_modifier_effects_modifier_options_option_id",
                        column: x => x.option_id,
                        principalSchema: "catalog",
                        principalTable: "modifier_options",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_category_id",
                schema: "catalog",
                table: "menu_items",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_store_id_category_id",
                schema: "catalog",
                table: "menu_items",
                columns: new[] { "store_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_categories_store_id_sort_order",
                schema: "catalog",
                table: "categories",
                columns: new[] { "store_id", "sort_order" });

            migrationBuilder.CreateIndex(
                name: "ix_combo_components_component_item_id",
                schema: "catalog",
                table: "combo_components",
                column: "component_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_item_modifier_groups_group_id",
                schema: "catalog",
                table: "menu_item_modifier_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_modifier_effects_ingredient_id",
                schema: "catalog",
                table: "modifier_effects",
                column: "ingredient_id");

            migrationBuilder.CreateIndex(
                name: "ix_modifier_options_group_id",
                schema: "catalog",
                table: "modifier_options",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_recipe_lines_ingredient_id",
                schema: "catalog",
                table: "recipe_lines",
                column: "ingredient_id");

            migrationBuilder.AddForeignKey(
                name: "fk_menu_items_categories_category_id",
                schema: "catalog",
                table: "menu_items",
                column: "category_id",
                principalSchema: "catalog",
                principalTable: "categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_menu_items_categories_category_id",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "combo_components",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "depleted_ingredients",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "menu_item_modifier_groups",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "menu_item_sizes",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "modifier_effects",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "recipe_lines",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "modifier_options",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "modifier_groups",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "ix_menu_items_category_id",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropIndex(
                name: "ix_menu_items_store_id_category_id",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "allergens",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "availability_note",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "availability_reason",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "calories",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "created_at",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "image_path",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "is_combo",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "is_deleted",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "station",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "store_id",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "tax_category",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "updated_at",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "updated_by",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "catalog",
                table: "menu_items");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60);

            migrationBuilder.AlterColumn<string>(
                name: "description",
                schema: "catalog",
                table: "menu_items",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category",
                schema: "catalog",
                table: "menu_items",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "menu_item_size",
                schema: "catalog",
                columns: table => new
                {
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    size = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_item_size", x => new { x.menu_item_id, x.id });
                    table.ForeignKey(
                        name: "fk_menu_item_size_menu_items_menu_item_id",
                        column: x => x.menu_item_id,
                        principalSchema: "catalog",
                        principalTable: "menu_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }
    }
}
