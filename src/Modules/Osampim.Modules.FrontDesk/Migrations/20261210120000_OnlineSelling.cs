using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.FrontDesk.Migrations
{
    /// <inheritdoc />
    public partial class OnlineSelling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "photos",
                schema: "frontdesk",
                table: "room_types",
                type: "text[]",
                nullable: false,
                defaultValue: new List<string>());

            migrationBuilder.AddColumn<bool>(
                name: "is_online",
                schema: "frontdesk",
                table: "rate_plans",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_online",
                schema: "frontdesk",
                table: "rate_plans");

            migrationBuilder.DropColumn(
                name: "photos",
                schema: "frontdesk",
                table: "room_types");
        }
    }
}
