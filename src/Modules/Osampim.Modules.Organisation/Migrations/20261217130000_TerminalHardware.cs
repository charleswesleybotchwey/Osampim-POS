using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Organisation.Migrations
{
    /// <inheritdoc />
    public partial class TerminalHardware : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "hardware_json",
                schema: "org",
                table: "terminals",
                type: "character varying(2000)",
                nullable: true,
                maxLength: 2000);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "hardware_json",
                schema: "org",
                table: "terminals");
        }
    }
}
