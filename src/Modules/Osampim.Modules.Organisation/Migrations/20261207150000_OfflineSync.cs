using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Organisation.Migrations
{
    /// <inheritdoc />
    public partial class OfflineSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "failed_operations",
                schema: "org",
                table: "terminals",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_sync_at",
                schema: "org",
                table: "terminals",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pending_operations",
                schema: "org",
                table: "terminals",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "failed_operations",
                schema: "org",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "last_sync_at",
                schema: "org",
                table: "terminals");

            migrationBuilder.DropColumn(
                name: "pending_operations",
                schema: "org",
                table: "terminals");
        }
    }
}
