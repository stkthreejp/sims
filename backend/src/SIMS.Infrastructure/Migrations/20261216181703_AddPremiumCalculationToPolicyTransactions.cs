using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPremiumCalculationToPolicyTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PremiumCalculationJson",
                table: "policy_transactions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PremiumCalculationMethod",
                table: "policy_transactions",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PremiumCalculationJson",
                table: "policy_transactions");

            migrationBuilder.DropColumn(
                name: "PremiumCalculationMethod",
                table: "policy_transactions");
        }
    }
}
