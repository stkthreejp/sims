using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Attachments;
using SIMS.Application.DTOs.OutboundCommunications;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class AutomatedEmailTests
{
    private const string IssuedEvent = "policy.transaction.issued";
    private static readonly DateTime Expiration = new(2027, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    // ── Queuing (workflow engine) ─────────────────────────────────────────────

    [Fact]
    public async Task FireEvent_WithSendDateFormula_QueuesEmailForThatMorning()
    {
        var f = await Fixture.CreateAsync(sendDateFormula: "ExpirationDate-90d");

        await f.FireAsync();

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.Equal(AutomatedEmailStatus.Pending, email.Status);
        Assert.Equal(Expiration.AddDays(-90).AddHours(AutomatedEmailSchedule.SendHourUtc), email.DueAt);
        Assert.Equal(f.Transaction.Id, email.PolicyTransactionId);
        Assert.Equal(f.Policy.Id, email.PolicyId);
        Assert.Equal(IssuedEvent, email.EventName);
    }

    [Fact]
    public async Task FireEvent_NoFormula_QueuesEmailDueNow()
    {
        var f = await Fixture.CreateAsync();
        var before = DateTime.UtcNow;

        await f.FireAsync();

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.InRange(email.DueAt, before, DateTime.UtcNow);
    }

    [Fact]
    public async Task FireEvent_SendDateAlreadyPassed_RecordsSkipped()
    {
        var f = await Fixture.CreateAsync(sendDateFormula: "EffectiveDate-30d", transactionEffective: new DateOnly(2020, 1, 1));

        await f.FireAsync();

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.Equal(AutomatedEmailStatus.Skipped, email.Status);
        Assert.Contains("already passed", email.Note);
    }

    [Fact]
    public async Task FireEvent_Twice_QueuesOnce()
    {
        var f = await Fixture.CreateAsync(sendDateFormula: "ExpirationDate-90d");

        await f.FireAsync();
        await f.FireAsync();

        Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
    }

    [Fact]
    public async Task FireEvent_ConditionNotMet_QueuesNothing()
    {
        var f = await Fixture.CreateAsync(condition: "TransactionType=Cancellation");

        await f.FireAsync();

        Assert.Empty(await f.Db.Set<AutomatedEmail>().ToListAsync());
    }

    // ── Processing ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Process_DraftMode_CreatesDraftToAgentWithGeneratedAttachment()
    {
        var f = await Fixture.CreateAsync(sendMode: WorkflowEmailSendMode.Draft, withAttachmentTemplate: true);
        await f.FireAsync();

        var processed = await f.Service.ProcessDueAsync(DateTime.UtcNow);

        Assert.Equal(1, processed);
        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.True(email.Status == AutomatedEmailStatus.DraftCreated, email.Note);
        var comm = await f.Db.Set<OutboundCommunication>().Include(c => c.Attachments).SingleAsync();
        Assert.Equal(email.OutboundCommunicationId, comm.Id);
        Assert.Equal(OutboundCommunicationStatus.Draft, comm.Status);
        Assert.Equal("agent@example.com", comm.ToAddress);
        Assert.Equal("uw@example.com", comm.CcAddresses);
        Assert.Equal("uw@example.com", comm.FromAddress);
        Assert.Equal(OutboundCommunicationEntityType.Policy, comm.EntityType);
        Assert.Equal(f.Policy.Id, comm.EntityId);
        Assert.Equal(f.Transaction.Id, comm.PolicyTransactionId);
        Assert.NotNull(f.Outbound.LastCreate!.TemplateId);
        Assert.Equal(string.Empty, f.Outbound.LastCreate.Subject); // the template's subject is used
        Assert.Equal(OutboundCommunicationPurpose.Binder, comm.Purpose);
        Assert.Single(comm.Attachments);
        Assert.Equal(DocumentType.Invoice, f.Documents.LastDocumentType);
        Assert.Equal(0, f.Outbound.SendCount);
    }

    [Fact]
    public async Task Process_AutomaticMode_SendsEmail()
    {
        var f = await Fixture.CreateAsync(sendMode: WorkflowEmailSendMode.Automatic);
        await f.FireAsync();

        await f.Service.ProcessDueAsync(DateTime.UtcNow);

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.Equal(AutomatedEmailStatus.Sent, email.Status);
        Assert.Equal(1, f.Outbound.SendCount);
        Assert.Equal(OutboundCommunicationStatus.Sent, (await f.Db.Set<OutboundCommunication>().SingleAsync()).Status);
    }

    [Fact]
    public async Task Process_PolicyCancelled_SkipsWithoutEmail()
    {
        var f = await Fixture.CreateAsync(sendMode: WorkflowEmailSendMode.Automatic);
        await f.FireAsync();
        f.Policy.Status = PolicyStatus.Cancelled;
        await f.Db.SaveChangesAsync();

        await f.Service.ProcessDueAsync(DateTime.UtcNow);

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.Equal(AutomatedEmailStatus.Skipped, email.Status);
        Assert.Empty(await f.Db.Set<OutboundCommunication>().ToListAsync());
        Assert.Equal(0, f.Outbound.SendCount);
    }

    [Fact]
    public async Task Process_NotYetDue_DoesNothing()
    {
        var f = await Fixture.CreateAsync(sendDateFormula: "ExpirationDate-90d");
        await f.FireAsync();

        Assert.Equal(0, await f.Service.ProcessDueAsync(DateTime.UtcNow));
        Assert.Equal(1, await f.Service.ProcessDueAsync(Expiration.AddDays(-89)));
    }

    [Fact]
    public async Task Process_AgentHasNoEmail_Fails()
    {
        var f = await Fixture.CreateAsync(agentEmail: null);
        await f.FireAsync();

        await f.Service.ProcessDueAsync(DateTime.UtcNow);

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.Equal(AutomatedEmailStatus.Failed, email.Status);
        Assert.Contains("Agent", email.Note);
    }

    [Fact]
    public async Task Process_WithRealEmailService_MergesTemplateSubjectAndBody()
    {
        var f = await Fixture.CreateAsync(sendMode: WorkflowEmailSendMode.Draft, realOutbound: true);
        await f.FireAsync();

        await f.Service.ProcessDueAsync(DateTime.UtcNow);

        var email = Assert.Single(await f.Db.Set<AutomatedEmail>().ToListAsync());
        Assert.True(email.Status == AutomatedEmailStatus.DraftCreated, email.Note);
        var comm = await f.Db.Set<OutboundCommunication>().SingleAsync();
        Assert.Equal("Bound: GL-100", comm.Subject);
        Assert.Contains("Hi Ann Agent, policy GL-100 is bound.", comm.BodyHtml);
        Assert.Equal(OutboundCommunicationSenderType.System, comm.SenderType);
    }

    // ── Recipients ───────────────────────────────────────────────────────────

    [Fact]
    public void ResolveRecipients_TokensAndLiterals()
    {
        var parties = new AutomatedEmailService.RecipientParties(
            new("agent@x.com", "Agent A"), new("uw@x.com", "UW"), null, new("ins@x.com", "Insured"));

        var r = AutomatedEmailService.ResolveRecipients("Agent; Underwriter, ops@x.com, AssistantUW, agent@x.com, Bogus", parties);

        Assert.Equal(new[] { "agent@x.com", "uw@x.com", "ops@x.com" }, r.Addresses.Select(a => a.Address));
        Assert.Equal(new[] { "AssistantUW", "Bogus" }, r.Missing);
    }

    [Theory]
    [InlineData("Agent", true, null)]
    [InlineData("", true, "required")]
    [InlineData("", false, null)]
    [InlineData("Agent, someone@x.com", true, null)]
    [InlineData("Accounting", true, "Unknown recipient")]
    public void ValidateRecipientSpec(string spec, bool required, string? errorContains)
    {
        var error = AutomatedEmailService.ValidateRecipientSpec(spec, required);
        if (errorContains == null) Assert.Null(error);
        else Assert.Contains(errorContains, error);
    }

    [Theory]
    [InlineData("Standard Invoice", DocumentType.Invoice)]
    [InlineData("GL Binder", DocumentType.Binder)]
    [InlineData("Welcome letter", DocumentType.Correspondence)]
    public void GuessDocumentType(string name, DocumentType expected)
        => Assert.Equal(expected, AutomatedEmailService.GuessDocumentType(name));

    // ── Fixture ──────────────────────────────────────────────────────────────

    private sealed class Fixture
    {
        public required ApplicationDbContext Db { get; init; }
        public required WorkflowEngineService Engine { get; init; }
        public required AutomatedEmailService Service { get; init; }
        public required FakeDocuments Documents { get; init; }
        public required FakeOutbound Outbound { get; init; }
        public required PolicyTransaction Transaction { get; init; }
        public required Policy Policy { get; init; }

        public Task FireAsync() =>
            Engine.FireEventAsync(IssuedEvent, TaskEntityType.PolicyTransaction, Transaction.Id, new Dictionary<string, object>());

        public static async Task<Fixture> CreateAsync(
            string? condition = null,
            string? sendDateFormula = null,
            WorkflowEmailSendMode sendMode = WorkflowEmailSendMode.Draft,
            bool withAttachmentTemplate = false,
            string? agentEmail = "agent@example.com",
            DateOnly? transactionEffective = null,
            bool realOutbound = false)
        {
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options);

            var uw = new User { Id = Guid.NewGuid(), FirstName = "Una", LastName = "Writer", Email = "uw@example.com", UserName = "uw" };
            var agent = new Agent { Name = "Ann Agent", Email = agentEmail };
            var insured = new Insured { State = "GA", CompanyName = "Acme Logging", CreatedById = uw.Id };
            var carrier = new Carrier { Name = "Carrier" };
            var submission = new Submission
            {
                InsuredId = insured.Id, UnderwriterId = uw.Id, AgentId = agent.Id, CreatedById = uw.Id, SubmissionNumber = "S-1",
            };
            var quote = new Quote { SubmissionId = submission.Id, CarrierId = carrier.Id, CreatedById = uw.Id, QuoteNumber = "Q-1" };
            var policy = new Policy
            {
                PolicyNumber = "GL-100",
                SubmissionId = submission.Id,
                BoundQuoteId = quote.Id,
                CarrierId = carrier.Id,
                LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                EffectiveDate = new DateOnly(2026, 12, 1),
                ExpirationDate = DateOnly.FromDateTime(Expiration),
                Status = PolicyStatus.Active,
            };
            var transaction = new PolicyTransaction
            {
                PolicyId = policy.Id,
                TransactionType = TransactionType.NewBusiness,
                Status = PolicyTransactionStatus.Issued,
                TransactionNumber = "TXN-1",
                EffectiveDate = transactionEffective ?? new DateOnly(2026, 12, 1),
            };

            var emailTemplate = new DocumentTemplate
            {
                Name = "Bind email",
                Kind = DocumentTemplateKind.Email,
                EntityType = TemplateEntityType.Policy,
                SubjectTemplate = "Bound: {{PolicyNumber}}",
                EmailBodyHtml = "<p>Hi {{AgentName}}, policy {{PolicyNumber}} is bound.</p>",
                CreatedById = uw.Id,
            };
            var invoiceTemplate = new DocumentTemplate
            {
                Name = "Standard Invoice",
                Kind = DocumentTemplateKind.Document,
                EntityType = TemplateEntityType.Policy,
                HtmlContent = "<p>{{Invoice.Number}}</p>",
                CreatedById = uw.Id,
            };

            var systemEvent = new SystemEvent { EventName = IssuedEvent };
            var template = new WorkflowTemplate
            {
                Name = "Policy issued",
                TriggerEventId = systemEvent.Id,
                EntityType = TaskEntityType.PolicyTransaction,
            };
            var action = new WorkflowEmailAction
            {
                WorkflowTemplateId = template.Id,
                Name = "Binder and invoice to agent",
                StepOrder = 1,
                TriggerCondition = condition,
                EmailTemplateId = emailTemplate.Id,
                Purpose = OutboundCommunicationPurpose.Binder,
                ToRecipients = "Agent",
                CcRecipients = "Underwriter",
                SendMode = sendMode,
                SendDateFormula = sendDateFormula,
                AttachmentTemplateIds = withAttachmentTemplate ? [invoiceTemplate.Id] : [],
            };

            db.AddRange(uw, agent, insured, carrier, submission, quote, policy, transaction,
                emailTemplate, invoiceTemplate, systemEvent, template, action);
            await db.SaveChangesAsync();

            var documents = new FakeDocuments(db, quote.Id, uw.Id);
            var outbound = new FakeOutbound(db);
            var sp = new ServiceCollection().AddSingleton<DbContext>(db).BuildServiceProvider();
            var engine = new WorkflowEngineService(sp, new DueDateFormulaService(sp), NullLogger<WorkflowEngineService>.Instance);
            IOutboundCommunicationService emailService = realOutbound
                ? new OutboundCommunicationService(db, new DocumentMergeService(), new NoSend())
                : outbound;
            var service = new AutomatedEmailService(sp, emailService, documents, NullLogger<AutomatedEmailService>.Instance);

            return new Fixture
            {
                Db = db, Engine = engine, Service = service, Documents = documents, Outbound = outbound,
                Transaction = transaction, Policy = policy,
            };
        }
    }

    /// <summary>Stands in for the M365 email service: stores the email it is asked to create (the
    /// real service also merges the template, which is covered by its own code paths).</summary>
    private sealed class FakeOutbound(ApplicationDbContext db) : IOutboundCommunicationService
    {
        public int SendCount { get; private set; }
        public OutboundCommunicationCreateDto? LastCreate { get; private set; }

        public async Task<Result<OutboundCommunicationDto>> CreateDraftAsync(OutboundCommunicationCreateDto dto, Guid createdById)
        {
            LastCreate = dto;
            var c = new OutboundCommunication
            {
                EntityType = dto.EntityType, EntityId = dto.EntityId, PolicyTransactionId = dto.PolicyTransactionId,
                Purpose = dto.Purpose, TemplateId = dto.TemplateId, ToAddress = dto.ToAddress, CcAddresses = dto.CcAddresses,
                FromAddress = dto.FromAddress, SenderType = dto.SenderType, Subject = dto.Subject, CreatedById = createdById,
            };
            foreach (var id in dto.AttachmentIds)
                c.Attachments.Add(new OutboundCommunicationAttachment { AttachmentId = id });
            db.Add(c);
            await db.SaveChangesAsync();
            return Result<OutboundCommunicationDto>.Success(new OutboundCommunicationDto { Id = c.Id });
        }

        public async Task<Result<OutboundCommunicationDto>> SendAsync(Guid id, Guid userId)
        {
            SendCount++;
            var c = await db.Set<OutboundCommunication>().FirstAsync(x => x.Id == id);
            c.Status = OutboundCommunicationStatus.Sent;
            await db.SaveChangesAsync();
            return Result<OutboundCommunicationDto>.Success(new OutboundCommunicationDto { Id = id });
        }

        public Task<IEnumerable<OutboundCommunicationListItemDto>> GetForEntityAsync(OutboundCommunicationEntityType entityType, Guid entityId, Guid? policyTransactionId = null) => throw new NotSupportedException();
        public Task<Result<OutboundCommunicationDto>> GetByIdAsync(Guid id) => throw new NotSupportedException();
        public Task<Result<OutboundCommunicationDto>> UpdateDraftAsync(Guid id, OutboundCommunicationUpdateDto dto) => throw new NotSupportedException();
        public Task<Result<OutboundCommunicationDto>> UpdateStatusAsync(Guid id, OutboundCommunicationStatusUpdateDto dto, Guid userId) => throw new NotSupportedException();
    }

    private sealed class NoSend : IOutboundEmailSenderService
    {
        public Task<Result<OutboundEmailSendResult>> SendAsync(OutboundCommunication communication, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Draft mode must not send.");
    }

    private sealed class FakeDocuments(ApplicationDbContext db, Guid quoteId, Guid userId) : IDocumentGenerationService
    {
        public DocumentType? LastDocumentType { get; private set; }

        public Task<Result<GeneratedDocumentDto>> GenerateAsync(Guid templateId, TemplateEntityType entityType, Guid entityId, DocumentType? documentType, Guid userId)
            => CreateAsync(documentType ?? DocumentType.Other, null);

        public Task<Result<GeneratedDocumentDto>> GenerateForPolicyTransactionAsync(Guid templateId, Guid policyId, Guid policyTransactionId, DocumentType documentType, Guid userId)
            => CreateAsync(documentType, policyTransactionId);

        private async Task<Result<GeneratedDocumentDto>> CreateAsync(DocumentType type, Guid? transactionId)
        {
            LastDocumentType = type;
            var attachment = new Attachment
            {
                QuoteId = quoteId,
                PolicyTransactionId = transactionId,
                EntityType = DocumentEntityType.Policy,
                DocumentType = type,
                FileName = "doc.pdf",
                BlobPath = "x",
                ContentType = "application/pdf",
                UploadedById = userId,
            };
            db.Add(attachment);
            await db.SaveChangesAsync();
            return Result<GeneratedDocumentDto>.Success(new GeneratedDocumentDto("https://x", new AttachmentDto { Id = attachment.Id }));
        }
    }
}
