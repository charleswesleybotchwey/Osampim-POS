using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Events.Migrations
{
    /// <inheritdoc />
    public partial class GuestLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "guest_id",
                schema: "events",
                table: "events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_events_guest_id",
                schema: "events",
                table: "events",
                column: "guest_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_events_guest_id",
                schema: "events",
                table: "events");

            migrationBuilder.DropColumn(
                name: "guest_id",
                schema: "events",
                table: "events");
        }
    }
}
