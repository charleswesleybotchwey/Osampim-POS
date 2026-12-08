using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Accounting.Migrations
{
    /// <inheritdoc />
    public partial class StatementsAndCostCentres : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cost_centres",
                schema: "accounting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sources = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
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
                    table.PrimaryKey("pk_cost_centres", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "budgets",
                schema: "accounting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost_centre_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,4)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_budgets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "year_closings",
                schema: "accounting",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    net_profit = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reopened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reopened_by_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reopen_reason = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_year_closings", x => x.id);
                });

            migrationBuilder.AddColumn<Guid>(
                name: "cost_centre_id",
                schema: "accounting",
                table: "journal_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_cost_centres_company_id_code",
                schema: "accounting",
                table: "cost_centres",
                columns: new[] { "company_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_budgets_company_id_year_account_id",
                schema: "accounting",
                table: "budgets",
                columns: new[] { "company_id", "year", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_year_closings_company_id_year",
                schema: "accounting",
                table: "year_closings",
                columns: new[] { "company_id", "year" });

            migrationBuilder.CreateIndex(
                name: "ix_journal_lines_cost_centre_id",
                schema: "accounting",
                table: "journal_lines",
                column: "cost_centre_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_journal_lines_cost_centre_id",
                schema: "accounting",
                table: "journal_lines");

            migrationBuilder.DropColumn(
                name: "cost_centre_id",
                schema: "accounting",
                table: "journal_lines");

            migrationBuilder.DropTable(
                name: "year_closings",
                schema: "accounting");


            migrationBuilder.DropTable(
                name: "budgets",
                schema: "accounting");


            migrationBuilder.DropTable(
                name: "cost_centres",
                schema: "accounting");
        }
    }
}
