using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Portal.Migrations
{
    /// <inheritdoc />
    public partial class StayPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "wifi_name",
                schema: "portal",
                table: "sites",
                type: "character varying(64)",
                nullable: true,
                maxLength: 64);

            migrationBuilder.AddColumn<string>(
                name: "wifi_password",
                schema: "portal",
                table: "sites",
                type: "character varying(64)",
                nullable: true,
                maxLength: 64);

            migrationBuilder.AddColumn<string>(
                name: "checkout_time",
                schema: "portal",
                table: "sites",
                type: "character varying(8)",
                nullable: true,
                maxLength: 8);

            migrationBuilder.AddColumn<Guid>(
                name: "room_service_outlet_id",
                schema: "portal",
                table: "sites",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "stay_id",
                schema: "portal",
                table: "guest_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_guest_requests_stay_id",
                schema: "portal",
                table: "guest_requests",
                column: "stay_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_guest_requests_stay_id",
                schema: "portal",
                table: "guest_requests");

            migrationBuilder.DropColumn(
                name: "stay_id",
                schema: "portal",
                table: "guest_requests");

            migrationBuilder.DropColumn(
                name: "room_service_outlet_id",
                schema: "portal",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "checkout_time",
                schema: "portal",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "wifi_password",
                schema: "portal",
                table: "sites");

            migrationBuilder.DropColumn(
                name: "wifi_name",
                schema: "portal",
                table: "sites");
        }
    }
}
