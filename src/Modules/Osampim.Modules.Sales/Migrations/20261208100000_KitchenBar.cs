using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Sales.Migrations
{
    /// <inheritdoc />
    public partial class KitchenBar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "tab_limit",
                schema: "sales",
                table: "orders",
                type: "numeric(18,4)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "comp_by",
                schema: "sales",
                table: "order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "comp_reason",
                schema: "sales",
                table: "order_lines",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "promo_name",
                schema: "sales",
                table: "order_lines",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "sent_qty",
                schema: "sales",
                table: "order_lines",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "happy_hours",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    discount_pct = table.Column<decimal>(type: "numeric(9,4)", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: true),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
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
                    table.PrimaryKey("pk_happy_hours", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_happy_hours_company_id",
                schema: "sales",
                table: "happy_hours",
                column: "company_id");

            migrationBuilder.CreateTable(
                name: "kitchen_tickets",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bumped_by = table.Column<Guid>(type: "uuid", nullable: true),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    customer_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    is_void = table.Column<bool>(type: "boolean", nullable: false),
                    number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    order_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rush = table.Column<bool>(type: "boolean", nullable: false),
                    served_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    station = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    table_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    waiter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    waiter_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kitchen_tickets", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_tickets_order_id",
                schema: "sales",
                table: "kitchen_tickets",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_tickets_outlet_id_status",
                schema: "sales",
                table: "kitchen_tickets",
                columns: new[] { "outlet_id", "status" });

            migrationBuilder.CreateTable(
                name: "kitchen_ticket_items",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    done = table.Column<bool>(type: "boolean", nullable: false),
                    modifiers = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    notes = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kitchen_ticket_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_kitchen_ticket_items_kitchen_tickets_ticket_id",
                        column: x => x.ticket_id,
                        principalSchema: "sales",
                        principalTable: "kitchen_tickets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_ticket_items_ticket_id",
                schema: "sales",
                table: "kitchen_ticket_items",
                column: "ticket_id");

            migrationBuilder.Sql("UPDATE sales.order_lines SET sent_qty = qty WHERE station IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "kitchen_ticket_items",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "kitchen_tickets",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "happy_hours",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "comp_by",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "comp_reason",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "promo_name",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "sent_qty",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "tab_limit",
                schema: "sales",
                table: "orders");
        }
    }
}
