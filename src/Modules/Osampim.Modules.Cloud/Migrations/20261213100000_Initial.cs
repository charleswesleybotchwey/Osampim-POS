using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Cloud.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "cloud");

            migrationBuilder.CreateTable(
                name: "sites",
                schema: "cloud",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key_prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    app_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    branch_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    branch_code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    health_json = table.Column<string>(type: "jsonb", nullable: true),
                    last_snapshot_date = table.Column<DateOnly>(type: "date", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sites", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "snapshots",
                schema: "cloud",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    metrics_json = table.Column<string>(type: "jsonb", nullable: false),
                    breakdowns_json = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_snapshots", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "alerts",
                schema: "cloud",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    message = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cleared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alerts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "hub_links",
                schema: "cloud",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hub_url = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    hub_company = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    site_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    linked_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    last_push_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    backfill_from = table.Column<DateOnly>(type: "date", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_hub_links", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sites_company_id",
                schema: "cloud",
                table: "sites",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_sites_key_prefix",
                schema: "cloud",
                table: "sites",
                column: "key_prefix");

            migrationBuilder.CreateIndex(
                name: "ix_snapshots_site_id_date",
                schema: "cloud",
                table: "snapshots",
                columns: new[] { "site_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_snapshots_date",
                schema: "cloud",
                table: "snapshots",
                column: "date");

            migrationBuilder.CreateIndex(
                name: "ix_alerts_site_id_kind_cleared_at",
                schema: "cloud",
                table: "alerts",
                columns: new[] { "site_id", "kind", "cleared_at" });

            migrationBuilder.CreateIndex(
                name: "ix_alerts_company_id_cleared_at",
                schema: "cloud",
                table: "alerts",
                columns: new[] { "company_id", "cleared_at" });

            migrationBuilder.CreateIndex(
                name: "ix_hub_links_branch_id",
                schema: "cloud",
                table: "hub_links",
                column: "branch_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "hub_links",
                schema: "cloud");

            migrationBuilder.DropTable(
                name: "alerts",
                schema: "cloud");

            migrationBuilder.DropTable(
                name: "snapshots",
                schema: "cloud");

            migrationBuilder.DropTable(
                name: "sites",
                schema: "cloud");
        }
    }
}
