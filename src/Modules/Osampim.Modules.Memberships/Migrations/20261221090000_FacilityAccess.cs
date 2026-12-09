using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Memberships.Migrations
{
    /// <inheritdoc />
    public partial class FacilityAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "facility_ids",
                schema: "memberships",
                table: "plans",
                type: "text[]",
                nullable: false,
                defaultValue: new List<string>());

            migrationBuilder.AddColumn<Guid>(
                name: "facility_id",
                schema: "memberships",
                table: "visits",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_visits_facility_id",
                schema: "memberships",
                table: "visits",
                column: "facility_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_visits_facility_id",
                schema: "memberships",
                table: "visits");

            migrationBuilder.DropColumn(
                name: "facility_id",
                schema: "memberships",
                table: "visits");

            migrationBuilder.DropColumn(
                name: "facility_ids",
                schema: "memberships",
                table: "plans");
        }
    }
}
