using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBordereauxRunUndoSubmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UnsubmitReason",
                table: "bordereaux_runs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UnsubmittedAt",
                table: "bordereaux_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnsubmittedById",
                table: "bordereaux_runs",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UnsubmitReason",
                table: "bordereaux_runs");

            migrationBuilder.DropColumn(
                name: "UnsubmittedAt",
                table: "bordereaux_runs");

            migrationBuilder.DropColumn(
                name: "UnsubmittedById",
                table: "bordereaux_runs");
        }
    }
}
