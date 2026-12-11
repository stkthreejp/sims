using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEndorsementDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EndorsingPolicyId",
                table: "submissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AnnualPremium",
                table: "policy_versions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndorsementChangesJson",
                table: "policy_transactions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EndorsementQuoteId",
                table: "policy_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_submissions_EndorsingPolicyId",
                table: "submissions",
                column: "EndorsingPolicyId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_submissions_EndorsingPolicyId",
                table: "submissions");

            migrationBuilder.DropColumn(
                name: "EndorsingPolicyId",
                table: "submissions");

            migrationBuilder.DropColumn(
                name: "AnnualPremium",
                table: "policy_versions");

            migrationBuilder.DropColumn(
                name: "EndorsementChangesJson",
                table: "policy_transactions");

            migrationBuilder.DropColumn(
                name: "EndorsementQuoteId",
                table: "policy_transactions");
        }
    }
}
