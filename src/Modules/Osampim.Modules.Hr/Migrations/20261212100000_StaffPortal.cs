using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Hr.Migrations
{
    /// <inheritdoc />
    public partial class StaffPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "announcements",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    department = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    title = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    pinned = table.Column<bool>(type: "boolean", nullable: false),
                    requires_ack = table.Column<bool>(type: "boolean", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    published_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: true),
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
                    table.PrimaryKey("pk_announcements", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "announcement_reads",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    announcement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_announcement_reads", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shift_swaps",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    requester_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requester_shift_id = table.Column<Guid>(type: "uuid", nullable: true),
                    colleague_id = table.Column<Guid>(type: "uuid", nullable: false),
                    colleague_shift_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shift_swaps", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "profile_changes",
                schema: "hr",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    emergency_contact = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    bank_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    bank_account = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    momo_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    pay_method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_profile_changes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_announcements_company_id_published_at",
                schema: "hr",
                table: "announcements",
                columns: new[] { "company_id", "published_at" });

            migrationBuilder.CreateIndex(
                name: "ix_announcement_reads_announcement_id_employee_id",
                schema: "hr",
                table: "announcement_reads",
                columns: new[] { "announcement_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_announcement_reads_employee_id",
                schema: "hr",
                table: "announcement_reads",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_swaps_company_id_status",
                schema: "hr",
                table: "shift_swaps",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_shift_swaps_requester_id",
                schema: "hr",
                table: "shift_swaps",
                column: "requester_id");

            migrationBuilder.CreateIndex(
                name: "ix_shift_swaps_colleague_id",
                schema: "hr",
                table: "shift_swaps",
                column: "colleague_id");

            migrationBuilder.CreateIndex(
                name: "ix_profile_changes_company_id_status",
                schema: "hr",
                table: "profile_changes",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_profile_changes_employee_id",
                schema: "hr",
                table: "profile_changes",
                column: "employee_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "profile_changes",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "shift_swaps",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "announcement_reads",
                schema: "hr");

            migrationBuilder.DropTable(
                name: "announcements",
                schema: "hr");
        }
    }
}
