using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBordereauxOnceOnlyLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SubmissionReference",
                table: "bordereaux_runs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "bordereaux_runs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubmittedById",
                table: "bordereaux_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bordereaux_reported_items",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BordereauxRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    BordereauxProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    CarrierId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<long>(type: "bigint", nullable: false),
                    PolicyTransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReportingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ReportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bordereaux_reported_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_bordereaux_reported_items_bordereaux_runs_BordereauxRunId",
                        column: x => x.BordereauxRunId,
                        principalTable: "bordereaux_runs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bordereaux_reported_items_invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_runs_SubmittedById",
                table: "bordereaux_runs",
                column: "SubmittedById");

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_reported_items_BordereauxProfileId",
                table: "bordereaux_reported_items",
                column: "BordereauxProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_reported_items_BordereauxRunId",
                table: "bordereaux_reported_items",
                column: "BordereauxRunId");

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_reported_items_CarrierId_InvoiceId",
                table: "bordereaux_reported_items",
                columns: new[] { "CarrierId", "InvoiceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_reported_items_InvoiceId",
                table: "bordereaux_reported_items",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_bordereaux_reported_items_PolicyTransactionId",
                table: "bordereaux_reported_items",
                column: "PolicyTransactionId");

            migrationBuilder.AddForeignKey(
                name: "FK_bordereaux_runs_users_SubmittedById",
                table: "bordereaux_runs",
                column: "SubmittedById",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_bordereaux_runs_users_SubmittedById",
                table: "bordereaux_runs");

            migrationBuilder.DropTable(
                name: "bordereaux_reported_items");

            migrationBuilder.DropIndex(
                name: "IX_bordereaux_runs_SubmittedById",
                table: "bordereaux_runs");

            migrationBuilder.DropColumn(
                name: "SubmissionReference",
                table: "bordereaux_runs");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "bordereaux_runs");

            migrationBuilder.DropColumn(
                name: "SubmittedById",
                table: "bordereaux_runs");
        }
    }
}
