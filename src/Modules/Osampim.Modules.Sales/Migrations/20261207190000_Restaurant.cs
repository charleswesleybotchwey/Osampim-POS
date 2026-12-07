using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Sales.Migrations
{
    /// <inheritdoc />
    public partial class Restaurant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "bill_printed_at",
                schema: "sales",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "customer_phone",
                schema: "sales",
                table: "orders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivered_at",
                schema: "sales",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "delivery_address",
                schema: "sales",
                table: "orders",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "delivery_status",
                schema: "sales",
                table: "orders",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "dispatched_at",
                schema: "sales",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "merged_into_id",
                schema: "sales",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rider_name",
                schema: "sales",
                table: "orders",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "room_number",
                schema: "sales",
                table: "orders",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "tip_total",
                schema: "sales",
                table: "orders",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "tip",
                schema: "sales",
                table: "payments",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "dining_areas",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dining_areas", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dining_areas_outlet_id",
                schema: "sales",
                table: "dining_areas",
                column: "outlet_id");

            migrationBuilder.CreateTable(
                name: "dining_tables",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    area_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    name = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    needs_clearing = table.Column<bool>(type: "boolean", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seats = table.Column<int>(type: "integer", nullable: false),
                    shape = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    waiter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    width = table.Column<int>(type: "integer", nullable: false),
                    x = table.Column<int>(type: "integer", nullable: false),
                    y = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dining_tables", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dining_tables_area_id",
                schema: "sales",
                table: "dining_tables",
                column: "area_id");

            migrationBuilder.CreateIndex(
                name: "ix_dining_tables_outlet_id",
                schema: "sales",
                table: "dining_tables",
                column: "outlet_id");

            migrationBuilder.CreateIndex(
                name: "ix_orders_table_id",
                schema: "sales",
                table: "orders",
                column: "table_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dining_tables",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "dining_areas",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_orders_table_id",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "tip",
                schema: "sales",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "bill_printed_at",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "customer_phone",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "delivered_at",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "delivery_address",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "delivery_status",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "dispatched_at",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "merged_into_id",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "rider_name",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "room_number",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "tip_total",
                schema: "sales",
                table: "orders");
        }
    }
}
