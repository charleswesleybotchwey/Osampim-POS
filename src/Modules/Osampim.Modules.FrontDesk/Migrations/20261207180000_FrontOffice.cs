using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.FrontDesk.Migrations
{
    /// <inheritdoc />
    public partial class FrontOffice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "deposit_applied",
                schema: "frontdesk",
                table: "reservations",
                type: "numeric(18,4)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "stays",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    arrival = table.Column<DateOnly>(type: "date", nullable: false),
                    departure = table.Column<DateOnly>(type: "date", nullable: false),
                    checked_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    checked_in_by = table.Column<Guid>(type: "uuid", nullable: true),
                    checked_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    checked_out_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    adults = table.Column<int>(type: "integer", nullable: false),
                    children = table.Column<int>(type: "integer", nullable: false),
                    allow_charges = table.Column<bool>(type: "boolean", nullable: false),
                    folio_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    table.PrimaryKey("pk_stays", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "folios",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: true),
                    corporate_account_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    balance = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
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
                    table.PrimaryKey("pk_folios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "folio_postings",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    folio_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_date = table.Column<DateOnly>(type: "date", nullable: true),
                    reversal_of_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_folio_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_folio_postings", x => x.id);
                    table.ForeignKey(
                        name: "fk_folio_postings_folios_folio_id",
                        column: x => x.folio_id,
                        principalSchema: "frontdesk",
                        principalTable: "folios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "room_moves",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    moved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    moved_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_room_moves", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "business_days",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_business_days", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "night_audits",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    run_by = table.Column<Guid>(type: "uuid", nullable: true),
                    run_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    rooms_available = table.Column<int>(type: "integer", nullable: false),
                    rooms_sold = table.Column<int>(type: "integer", nullable: false),
                    room_revenue = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    tax_total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    other_revenue = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    payments = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    arrivals = table.Column<int>(type: "integer", nullable: false),
                    departures = table.Column<int>(type: "integer", nullable: false),
                    no_shows = table.Column<int>(type: "integer", nullable: false),
                    report = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_night_audits", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "corporate_invoices",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    corporate_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    amount_paid = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    notes = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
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
                    table.PrimaryKey("pk_corporate_invoices", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "corporate_invoice_lines",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    folio_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_corporate_invoice_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_corporate_invoice_lines_corporate_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "frontdesk",
                        principalTable: "corporate_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "invoice_payments",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_payments", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_payments_corporate_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "frontdesk",
                        principalTable: "corporate_invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stays_branch_id_status",
                schema: "frontdesk",
                table: "stays",
                columns: new[] { "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_stays_reservation_room_id",
                schema: "frontdesk",
                table: "stays",
                column: "reservation_room_id");

            migrationBuilder.CreateIndex(
                name: "ix_stays_room_id",
                schema: "frontdesk",
                table: "stays",
                column: "room_id");

            migrationBuilder.CreateIndex(
                name: "ix_stays_folio_id",
                schema: "frontdesk",
                table: "stays",
                column: "folio_id");

            migrationBuilder.CreateIndex(
                name: "ix_folios_branch_id_number",
                schema: "frontdesk",
                table: "folios",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_folios_reservation_id",
                schema: "frontdesk",
                table: "folios",
                column: "reservation_id");

            migrationBuilder.CreateIndex(
                name: "ix_folio_postings_folio_id",
                schema: "frontdesk",
                table: "folio_postings",
                column: "folio_id");

            migrationBuilder.CreateIndex(
                name: "ix_folio_postings_source_type_source_id",
                schema: "frontdesk",
                table: "folio_postings",
                columns: new[] { "source_type", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_folio_postings_business_date",
                schema: "frontdesk",
                table: "folio_postings",
                column: "business_date");

            migrationBuilder.CreateIndex(
                name: "ix_room_moves_stay_id",
                schema: "frontdesk",
                table: "room_moves",
                column: "stay_id");

            migrationBuilder.CreateIndex(
                name: "ix_business_days_branch_id",
                schema: "frontdesk",
                table: "business_days",
                column: "branch_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_night_audits_branch_id_business_date",
                schema: "frontdesk",
                table: "night_audits",
                columns: new[] { "branch_id", "business_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_corporate_invoices_branch_id_number",
                schema: "frontdesk",
                table: "corporate_invoices",
                columns: new[] { "branch_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_corporate_invoices_corporate_account_id",
                schema: "frontdesk",
                table: "corporate_invoices",
                column: "corporate_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_corporate_invoice_lines_invoice_id",
                schema: "frontdesk",
                table: "corporate_invoice_lines",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_payments_invoice_id",
                schema: "frontdesk",
                table: "invoice_payments",
                column: "invoice_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "invoice_payments",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "corporate_invoice_lines",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "corporate_invoices",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "night_audits",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "business_days",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "room_moves",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "folio_postings",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "folios",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "stays",
                schema: "frontdesk");

            migrationBuilder.DropColumn(
                name: "deposit_applied",
                schema: "frontdesk",
                table: "reservations");
        }
    }
}
