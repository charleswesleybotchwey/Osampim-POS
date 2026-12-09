using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.FrontDesk.Migrations
{
    /// <inheritdoc />
    public partial class GuestPortalToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "portal_token",
                schema: "frontdesk",
                table: "stays",
                type: "character varying(32)",
                nullable: true,
                maxLength: 32);

            migrationBuilder.CreateIndex(
                name: "ix_stays_portal_token",
                schema: "frontdesk",
                table: "stays",
                column: "portal_token");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stays_portal_token",
                schema: "frontdesk",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "portal_token",
                schema: "frontdesk",
                table: "stays");
        }
    }
}
