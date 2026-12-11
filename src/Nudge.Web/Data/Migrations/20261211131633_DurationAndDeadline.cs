using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nudge.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class DurationAndDeadline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "Deadline",
                table: "Items",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Duration",
                table: "Items",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Items_Duration",
                table: "Items",
                sql: "Duration IS NULL OR Duration BETWEEN 1 AND 10080");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Items_Duration",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Deadline",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "Duration",
                table: "Items");
        }
    }
}
