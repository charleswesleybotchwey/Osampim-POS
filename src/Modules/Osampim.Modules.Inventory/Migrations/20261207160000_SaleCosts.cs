using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Inventory.Migrations
{
    /// <inheritdoc />
    public partial class SaleCosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sale_costs",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ref_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ref_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ref_number = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    qty = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    cost = table.Column<decimal>(type: "numeric(18,4)", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sale_costs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sale_costs_company_id_at",
                schema: "inventory",
                table: "sale_costs",
                columns: new[] { "company_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_sale_costs_ref_type_ref_id",
                schema: "inventory",
                table: "sale_costs",
                columns: new[] { "ref_type", "ref_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sale_costs",
                schema: "inventory");
        }
    }
}
