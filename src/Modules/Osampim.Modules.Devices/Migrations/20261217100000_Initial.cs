using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Devices.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "devices");

            migrationBuilder.CreateTable(
                name: "clocks",
                schema: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    serial_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    lock_to_ip = table.Column<bool>(type: "boolean", nullable: false),
                    allowed_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    att_log_stamp = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    oper_log_stamp = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    punch_count = table.Column<int>(type: "integer", nullable: false),
                    last_punch_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    offline_alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accepted_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clocks", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "clock_users",
                schema: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pin = table.Column<int>(type: "integer", nullable: false),
                    employee_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "clock_commands",
                schema: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    command = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    done_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    return_code = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_commands", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "clock_punches",
                schema: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pin = table.Column<int>(type: "integer", nullable: false),
                    punched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    state = table.Column<int>(type: "integer", nullable: false),
                    verify = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clock_punches", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "key_cards",
                schema: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    guest_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    card_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    issued_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    terminal = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    closed_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_key_cards", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_clocks_serial_number",
                schema: "devices",
                table: "clocks",
                column: "serial_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clocks_company_id_status",
                schema: "devices",
                table: "clocks",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_users_company_id_pin",
                schema: "devices",
                table: "clock_users",
                columns: new[] { "company_id", "pin" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_users_company_id_employee_number",
                schema: "devices",
                table: "clock_users",
                columns: new[] { "company_id", "employee_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_commands_device_id_seq",
                schema: "devices",
                table: "clock_commands",
                columns: new[] { "device_id", "seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_commands_device_id_status",
                schema: "devices",
                table: "clock_commands",
                columns: new[] { "device_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_clock_punches_device_id_pin_punched_at",
                schema: "devices",
                table: "clock_punches",
                columns: new[] { "device_id", "pin", "punched_at" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clock_punches_company_id_received_at",
                schema: "devices",
                table: "clock_punches",
                columns: new[] { "company_id", "received_at" });

            migrationBuilder.CreateIndex(
                name: "ix_key_cards_stay_id",
                schema: "devices",
                table: "key_cards",
                column: "stay_id");

            migrationBuilder.CreateIndex(
                name: "ix_key_cards_branch_id_status",
                schema: "devices",
                table: "key_cards",
                columns: new[] { "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_key_cards_company_id_issued_at",
                schema: "devices",
                table: "key_cards",
                columns: new[] { "company_id", "issued_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "key_cards",
                schema: "devices");

            migrationBuilder.DropTable(
                name: "clock_punches",
                schema: "devices");

            migrationBuilder.DropTable(
                name: "clock_commands",
                schema: "devices");

            migrationBuilder.DropTable(
                name: "clock_users",
                schema: "devices");

            migrationBuilder.DropTable(
                name: "clocks",
                schema: "devices");
        }
    }
}
