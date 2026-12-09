using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Osampim.Modules.Inventory.Migrations
{
    /// <inheritdoc />
    public partial class BranchTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "to_branch_id",
                schema: "inventory",
                table: "transfers",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_transfers_to_branch_id",
                schema: "inventory",
                table: "transfers",
                column: "to_branch_id");

            migrationBuilder.Sql("UPDATE inventory.transfers t SET to_branch_id = l.branch_id FROM inventory.locations l WHERE l.id = t.to_location_id AND t.to_branch_id IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_transfers_to_branch_id",
                schema: "inventory",
                table: "transfers");

            migrationBuilder.DropColumn(
                name: "to_branch_id",
                schema: "inventory",
                table: "transfers");
        }
    }
}
