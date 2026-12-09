using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Sales.Migrations
{
    /// <inheritdoc />
    public partial class GatewayPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "gateway_charge_id",
                schema: "sales",
                table: "payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_gateway_charge_id",
                schema: "sales",
                table: "payments",
                column: "gateway_charge_id");

            migrationBuilder.AddColumn<Guid>(
                name: "gateway_charge_id",
                schema: "sales",
                table: "refunds",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "gateway_charge_id",
                schema: "sales",
                table: "refunds");

            migrationBuilder.DropIndex(
                name: "ix_payments_gateway_charge_id",
                schema: "sales",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "gateway_charge_id",
                schema: "sales",
                table: "payments");
        }
    }
}
