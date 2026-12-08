using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Maintenance.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "maintenance");

            migrationBuilder.CreateTable(
                name: "assets",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    category = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    location = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    serial = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    make = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    model = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    supplier = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    purchase_date = table.Column<DateOnly>(type: "date", nullable: true),
                    cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    salvage_value = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    useful_life_months = table.Column<int>(type: "integer", nullable: false),
                    depreciation_start = table.Column<DateOnly>(type: "date", nullable: true),
                    accumulated_depreciation = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    depreciated_to = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_until = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    disposed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    disposal_proceeds = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    meter_unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    current_meter = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    is_critical = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    acquisition_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    disposal_journal_id = table.Column<Guid>(type: "uuid", nullable: true),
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
                    table.PrimaryKey("pk_assets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "depreciation_runs",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    assets = table.Column<int>(type: "integer", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    posted_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depreciation_runs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "depreciation_lines",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depreciation_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_depreciation_lines_depreciation_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "maintenance",
                        principalTable: "depreciation_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tickets",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    title = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    description = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    category = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    location = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    room_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reported_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reported_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    assigned_to = table.Column<Guid>(type: "uuid", nullable: true),
                    assigned_to_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    room_block_id = table.Column<Guid>(type: "uuid", nullable: true),
                    blocked_until = table.Column<DateOnly>(type: "date", nullable: true),
                    labour_minutes = table.Column<int>(type: "integer", nullable: false),
                    labour_cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    parts_cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    external_cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tickets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ticket_photos",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    content_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    data = table.Column<string>(type: "text", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ticket_photos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ticket_logs",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    text = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    minutes = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ticket_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ticket_parts",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    ticket_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_document_number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ticket_parts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "schedules",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    instructions = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    category = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    every_days = table.Column<int>(type: "integer", nullable: false),
                    every_meter = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    next_due = table.Column<DateOnly>(type: "date", nullable: false),
                    last_done = table.Column<DateOnly>(type: "date", nullable: true),
                    last_meter = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    assigned_to = table.Column<Guid>(type: "uuid", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("pk_schedules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "utility_meters",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    initial_reading = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("pk_utility_meters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "utility_readings",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    reading = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    previous = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    units = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_utility_readings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fuel_logs",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    litres = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    meter = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    supplier = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fuel_logs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_assets_company_id_code",
                schema: "maintenance",
                table: "assets",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_assets_branch_id_category",
                schema: "maintenance",
                table: "assets",
                columns: new[] { "branch_id", "category" });

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_runs_branch_id_year_month",
                schema: "maintenance",
                table: "depreciation_runs",
                columns: new[] { "branch_id", "year", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_lines_run_id",
                schema: "maintenance",
                table: "depreciation_lines",
                column: "run_id");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_lines_asset_id",
                schema: "maintenance",
                table: "depreciation_lines",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_tickets_branch_id_number",
                schema: "maintenance",
                table: "tickets",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tickets_branch_id_status",
                schema: "maintenance",
                table: "tickets",
                columns: new[] { "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_tickets_asset_id",
                schema: "maintenance",
                table: "tickets",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_tickets_schedule_id",
                schema: "maintenance",
                table: "tickets",
                column: "schedule_id");

            migrationBuilder.CreateIndex(
                name: "ix_ticket_photos_ticket_id",
                schema: "maintenance",
                table: "ticket_photos",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_ticket_logs_ticket_id",
                schema: "maintenance",
                table: "ticket_logs",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_ticket_parts_ticket_id",
                schema: "maintenance",
                table: "ticket_parts",
                column: "ticket_id");

            migrationBuilder.CreateIndex(
                name: "ix_schedules_branch_id_next_due",
                schema: "maintenance",
                table: "schedules",
                columns: new[] { "branch_id", "next_due" });

            migrationBuilder.CreateIndex(
                name: "ix_schedules_asset_id",
                schema: "maintenance",
                table: "schedules",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_utility_meters_branch_id_name",
                schema: "maintenance",
                table: "utility_meters",
                columns: new[] { "branch_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_utility_readings_meter_id_date",
                schema: "maintenance",
                table: "utility_readings",
                columns: new[] { "meter_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_logs_asset_id_date",
                schema: "maintenance",
                table: "fuel_logs",
                columns: new[] { "asset_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_logs_branch_id_date",
                schema: "maintenance",
                table: "fuel_logs",
                columns: new[] { "branch_id", "date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fuel_logs",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "utility_readings",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "utility_meters",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "schedules",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "ticket_parts",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "ticket_logs",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "ticket_photos",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "tickets",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "depreciation_lines",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "depreciation_runs",
                schema: "maintenance");

            migrationBuilder.DropTable(
                name: "assets",
                schema: "maintenance");
        }
    }
}
