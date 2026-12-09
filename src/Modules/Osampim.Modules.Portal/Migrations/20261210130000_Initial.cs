using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Portal.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "portal");

            migrationBuilder.CreateTable(
                name: "sites",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    tagline = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    about = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    address = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    whats_app = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    hero_image_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    accent_color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    booking_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    hold_hours = table.Column<int>(type: "integer", nullable: false),
                    payment_instructions = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    terms = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    enquiries_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    qr_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    qr_ordering = table.Column<bool>(type: "boolean", nullable: false),
                    qr_send_to_kitchen = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sites", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "images",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    file_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    size = table.Column<int>(type: "integer", nullable: false),
                    bytes = table.Column<byte[]>(type: "bytea", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    uploaded_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_images", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "qr_points",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    table_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    label = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    token = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_qr_points", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "guest_requests",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    qr_point_id = table.Column<Guid>(type: "uuid", nullable: false),
                    table_id = table.Column<Guid>(type: "uuid", nullable: true),
                    label = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    customer_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    customer_phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    note = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    items_json = table.Column<string>(type: "jsonb", nullable: false),
                    item_count = table.Column<int>(type: "integer", nullable: false),
                    estimated_total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    access_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    handled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    handled_by = table.Column<Guid>(type: "uuid", nullable: true),
                    handled_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reject_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    order_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guest_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "online_bookings",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    token = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    arrival = table.Column<DateOnly>(type: "date", nullable: false),
                    departure = table.Column<DateOnly>(type: "date", nullable: false),
                    grand_total = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    deposit_required = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    hold_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_online_bookings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "enquiries",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    email = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    event_date = table.Column<DateOnly>(type: "date", nullable: true),
                    guests = table.Column<int>(type: "integer", nullable: true),
                    message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    staff_note = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    handled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    handled_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_enquiries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "channel_connections",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key_prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    webhook_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    secret = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    push_availability = table.Column<bool>(type: "boolean", nullable: false),
                    push_reservations = table.Column<bool>(type: "boolean", nullable: false),
                    horizon_days = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_inbound_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_push_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_channel_connections", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "channel_mappings",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    external_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    internal_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_channel_mappings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "channel_pushes",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    topic = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    from_date = table.Column<DateOnly>(type: "date", nullable: true),
                    to_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_error = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    response_code = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_channel_pushes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "channel_logs",
                schema: "portal",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    external_reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ok = table.Column<bool>(type: "boolean", nullable: false),
                    message = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_channel_logs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sites_branch_id",
                schema: "portal",
                table: "sites",
                column: "branch_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sites_company_id",
                schema: "portal",
                table: "sites",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_images_company_id_uploaded_at",
                schema: "portal",
                table: "images",
                columns: new[] { "company_id", "uploaded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_qr_points_token",
                schema: "portal",
                table: "qr_points",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_qr_points_outlet_id",
                schema: "portal",
                table: "qr_points",
                column: "outlet_id");

            migrationBuilder.CreateIndex(
                name: "ix_qr_points_table_id",
                schema: "portal",
                table: "qr_points",
                column: "table_id");

            migrationBuilder.CreateIndex(
                name: "ix_guest_requests_outlet_id_status",
                schema: "portal",
                table: "guest_requests",
                columns: new[] { "outlet_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_guest_requests_qr_point_id_created_at",
                schema: "portal",
                table: "guest_requests",
                columns: new[] { "qr_point_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_guest_requests_status_created_at",
                schema: "portal",
                table: "guest_requests",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_online_bookings_reservation_id",
                schema: "portal",
                table: "online_bookings",
                column: "reservation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_online_bookings_token",
                schema: "portal",
                table: "online_bookings",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_online_bookings_state_hold_until",
                schema: "portal",
                table: "online_bookings",
                columns: new[] { "state", "hold_until" });

            migrationBuilder.CreateIndex(
                name: "ix_online_bookings_branch_id_created_at",
                schema: "portal",
                table: "online_bookings",
                columns: new[] { "branch_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_enquiries_branch_id_status",
                schema: "portal",
                table: "enquiries",
                columns: new[] { "branch_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_enquiries_company_id_created_at",
                schema: "portal",
                table: "enquiries",
                columns: new[] { "company_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_channel_connections_key_prefix",
                schema: "portal",
                table: "channel_connections",
                column: "key_prefix",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_channel_connections_branch_id",
                schema: "portal",
                table: "channel_connections",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_channel_mappings_connection_id_kind_external_code",
                schema: "portal",
                table: "channel_mappings",
                columns: new[] { "connection_id", "kind", "external_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_channel_pushes_status_next_attempt_at",
                schema: "portal",
                table: "channel_pushes",
                columns: new[] { "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_channel_pushes_connection_id_topic_status",
                schema: "portal",
                table: "channel_pushes",
                columns: new[] { "connection_id", "topic", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_channel_logs_connection_id_at",
                schema: "portal",
                table: "channel_logs",
                columns: new[] { "connection_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "channel_logs",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "channel_pushes",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "channel_mappings",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "channel_connections",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "enquiries",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "online_bookings",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "guest_requests",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "qr_points",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "images",
                schema: "portal");

            migrationBuilder.DropTable(
                name: "sites",
                schema: "portal");
        }
    }
}
