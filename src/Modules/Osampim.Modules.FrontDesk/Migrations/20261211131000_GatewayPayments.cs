using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.FrontDesk.Migrations
{
    /// <inheritdoc />
    public partial class GatewayPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "gateway_charge_id",
                schema: "frontdesk",
                table: "reservation_deposits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "gateway_charge_id",
                schema: "frontdesk",
                table: "folio_postings",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "gateway_charge_id",
                schema: "frontdesk",
                table: "folio_postings");

            migrationBuilder.DropColumn(
                name: "gateway_charge_id",
                schema: "frontdesk",
                table: "reservation_deposits");
        }
    }
}
