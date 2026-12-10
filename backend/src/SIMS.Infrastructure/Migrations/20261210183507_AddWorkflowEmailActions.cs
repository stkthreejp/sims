using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkflowEmailActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "workflow_email_actions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StepOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    TriggerCondition = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EmailTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<int>(type: "integer", nullable: false),
                    ToRecipients = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CcRecipients = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReplyTo = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    AttachmentTemplateIds = table.Column<string>(type: "jsonb", nullable: false),
                    AttachExistingDocumentTypes = table.Column<string>(type: "jsonb", nullable: false),
                    SendMode = table.Column<int>(type: "integer", nullable: false),
                    SendDateFormula = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    OnlyIfPolicyActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_email_actions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_workflow_email_actions_DocumentTemplates_EmailTemplateId",
                        column: x => x.EmailTemplateId,
                        principalTable: "DocumentTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_workflow_email_actions_workflow_templates_WorkflowTemplateId",
                        column: x => x.WorkflowTemplateId,
                        principalTable: "workflow_templates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "automated_emails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowEmailActionId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EntityType = table.Column<int>(type: "integer", nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uuid", nullable: true),
                    PolicyTransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    QuoteId = table.Column<Guid>(type: "uuid", nullable: true),
                    SubmissionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DueAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    OutboundCommunicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_automated_emails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_automated_emails_outbound_communications_OutboundCommunicat~",
                        column: x => x.OutboundCommunicationId,
                        principalTable: "outbound_communications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_automated_emails_workflow_email_actions_WorkflowEmailAction~",
                        column: x => x.WorkflowEmailActionId,
                        principalTable: "workflow_email_actions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_automated_emails_OutboundCommunicationId",
                table: "automated_emails",
                column: "OutboundCommunicationId");

            migrationBuilder.CreateIndex(
                name: "IX_automated_emails_PolicyId",
                table: "automated_emails",
                column: "PolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_automated_emails_PolicyTransactionId",
                table: "automated_emails",
                column: "PolicyTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_automated_emails_Status_DueAt",
                table: "automated_emails",
                columns: new[] { "Status", "DueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_automated_emails_WorkflowEmailActionId_EntityId",
                table: "automated_emails",
                columns: new[] { "WorkflowEmailActionId", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_workflow_email_actions_EmailTemplateId",
                table: "workflow_email_actions",
                column: "EmailTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_email_actions_WorkflowTemplateId_StepOrder",
                table: "workflow_email_actions",
                columns: new[] { "WorkflowTemplateId", "StepOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "automated_emails");

            migrationBuilder.DropTable(
                name: "workflow_email_actions");
        }
    }
}
