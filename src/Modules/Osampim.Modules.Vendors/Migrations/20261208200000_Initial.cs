using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Vendors.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "vendors");

            migrationBuilder.CreateTable(
                name: "vendors",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    business_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    contact_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    tin = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    bank_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    bank_account = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    momo_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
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
                    table.PrimaryKey("pk_vendors", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_outlets",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_outlets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_users",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_contracts",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    rent = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    rent_period = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    revenue_share_percent = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    minimum_monthly_commission = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    commission_on_net_sales = table.Column<bool>(type: "boolean", nullable: false),
                    security_deposit = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    terminated_on = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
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
                    table.PrimaryKey("pk_vendor_contracts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_documents",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content_type = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    size = table.Column<int>(type: "integer", nullable: false),
                    data = table.Column<string>(type: "text", nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_documents", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "meters",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    serial = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    fixed_charge = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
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
                    table.PrimaryKey("pk_meters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "meter_readings",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    reading = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    previous = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    units = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    statement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meter_readings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_charges",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    statement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_charges", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "vendor_statements",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vendor_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    contract_id = table.Column<Guid>(type: "uuid", nullable: true),
                    period_from = table.Column<DateOnly>(type: "date", nullable: false),
                    period_to = table.Column<DateOnly>(type: "date", nullable: false),
                    bills = table.Column<int>(type: "integer", nullable: false),
                    sales = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    refunds = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    taxes = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    commission_base = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    commission_percent = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    commission = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    rent = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    utilities = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    other_charges = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    net = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    settled = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    prepared_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    issued_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vendor_statements", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "statement_lines",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    statement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_statement_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_statement_lines_vendor_statements_statement_id",
                        column: x => x.statement_id,
                        principalSchema: "vendors",
                        principalTable: "vendor_statements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "settlements",
                schema: "vendors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    vendor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    statement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlements", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vendors_company_id_code",
                schema: "vendors",
                table: "vendors",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_outlets_outlet_id",
                schema: "vendors",
                table: "vendor_outlets",
                column: "outlet_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_outlets_vendor_id",
                schema: "vendors",
                table: "vendor_outlets",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_users_user_id",
                schema: "vendors",
                table: "vendor_users",
                column: "user_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_users_vendor_id",
                schema: "vendors",
                table: "vendor_users",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_contracts_company_id_number",
                schema: "vendors",
                table: "vendor_contracts",
                columns: new[] { "company_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_contracts_vendor_id",
                schema: "vendors",
                table: "vendor_contracts",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_vendor_documents_vendor_id",
                schema: "vendors",
                table: "vendor_documents",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_meters_company_id_serial",
                schema: "vendors",
                table: "meters",
                columns: new[] { "company_id", "serial" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_meters_vendor_id",
                schema: "vendors",
                table: "meters",
                column: "vendor_id");

            migrationBuilder.CreateIndex(
                name: "ix_meter_readings_meter_id_date",
                schema: "vendors",
                table: "meter_readings",
                columns: new[] { "meter_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_meter_readings_vendor_id_statement_id",
                schema: "vendors",
                table: "meter_readings",
                columns: new[] { "vendor_id", "statement_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_charges_vendor_id_statement_id",
                schema: "vendors",
                table: "vendor_charges",
                columns: new[] { "vendor_id", "statement_id" });

            migrationBuilder.CreateIndex(
                name: "ix_vendor_statements_branch_id_number",
                schema: "vendors",
                table: "vendor_statements",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_vendor_statements_vendor_id_period_from",
                schema: "vendors",
                table: "vendor_statements",
                columns: new[] { "vendor_id", "period_from" });

            migrationBuilder.CreateIndex(
                name: "ix_statement_lines_statement_id",
                schema: "vendors",
                table: "statement_lines",
                column: "statement_id");

            migrationBuilder.CreateIndex(
                name: "ix_settlements_branch_id_number",
                schema: "vendors",
                table: "settlements",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_settlements_statement_id",
                schema: "vendors",
                table: "settlements",
                column: "statement_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "settlements",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "statement_lines",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_statements",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_charges",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "meter_readings",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "meters",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_documents",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_contracts",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_users",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendor_outlets",
                schema: "vendors");

            migrationBuilder.DropTable(
                name: "vendors",
                schema: "vendors");
        }
    }
}
