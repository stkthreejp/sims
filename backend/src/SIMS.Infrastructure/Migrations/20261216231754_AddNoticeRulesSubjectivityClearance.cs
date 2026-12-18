using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNoticeRulesSubjectivityClearance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "clearance_note",
                table: "quote_uw_writeup_conditions",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                table: "quote_uw_writeup_conditions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "satisfied_at",
                table: "quote_uw_writeup_conditions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "satisfied_by_id",
                table: "quote_uw_writeup_conditions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "satisfied_by_name",
                table: "quote_uw_writeup_conditions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AdditionalInterestCopyCount",
                table: "policy_cancellation_details",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "MailedDate",
                table: "policy_cancellation_details",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "NoticeRuleId",
                table: "policy_cancellation_details",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProofOfMailingAttachmentId",
                table: "policy_cancellation_details",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProofOfMailingMethod",
                table: "policy_cancellation_details",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProofOfMailingRecordedAt",
                table: "policy_cancellation_details",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProofOfMailingRecordedById",
                table: "policy_cancellation_details",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProofOfMailingReference",
                table: "policy_cancellation_details",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatutoryCitation",
                table: "policy_cancellation_details",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatutoryMinimumMailingDays",
                table: "policy_cancellation_details",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatutoryMinimumNoticeDays",
                table: "policy_cancellation_details",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "notice_requirement_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    notice_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason_scope = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    line_of_business = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    minimum_notice_days = table.Column<int>(type: "integer", nullable: false),
                    minimum_mailing_days = table.Column<int>(type: "integer", nullable: false),
                    citation = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                    expiration_date = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notice_requirement_rules", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notice_requirement_rules_state_code_notice_type",
                table: "notice_requirement_rules",
                columns: new[] { "state_code", "notice_type" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notice_requirement_rules");

            migrationBuilder.DropColumn(
                name: "clearance_note",
                table: "quote_uw_writeup_conditions");

            migrationBuilder.DropColumn(
                name: "due_date",
                table: "quote_uw_writeup_conditions");

            migrationBuilder.DropColumn(
                name: "satisfied_at",
                table: "quote_uw_writeup_conditions");

            migrationBuilder.DropColumn(
                name: "satisfied_by_id",
                table: "quote_uw_writeup_conditions");

            migrationBuilder.DropColumn(
                name: "satisfied_by_name",
                table: "quote_uw_writeup_conditions");

            migrationBuilder.DropColumn(
                name: "AdditionalInterestCopyCount",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "MailedDate",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "NoticeRuleId",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "ProofOfMailingAttachmentId",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "ProofOfMailingMethod",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "ProofOfMailingRecordedAt",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "ProofOfMailingRecordedById",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "ProofOfMailingReference",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "StatutoryCitation",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "StatutoryMinimumMailingDays",
                table: "policy_cancellation_details");

            migrationBuilder.DropColumn(
                name: "StatutoryMinimumNoticeDays",
                table: "policy_cancellation_details");
        }
    }
}
