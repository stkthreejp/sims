using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SIMS.Application.Common;
using SIMS.Application.DTOs.OutboundCommunications;
using SIMS.Application.DTOs.Tasks;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>
/// Turns queued <see cref="AutomatedEmail"/> rows into real emails: works out who they go to,
/// generates the attachments (e.g. binder and invoice PDFs), creates the email on the record,
/// and either leaves it as a draft for review or sends it.
/// </summary>
public class AutomatedEmailService : IAutomatedEmailService
{
    private const int BatchSize = 25;
    private const int MaxAttempts = 3;

    private static readonly PolicyTransactionStatus[] DeadTransactionStatuses =
        [PolicyTransactionStatus.Voided, PolicyTransactionStatus.Declined, PolicyTransactionStatus.Withdrawn];

    private readonly IServiceProvider _sp;
    private readonly IOutboundCommunicationService _outbound;
    private readonly IDocumentGenerationService _documents;
    private readonly ILogger<AutomatedEmailService> _logger;

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public AutomatedEmailService(
        IServiceProvider sp,
        IOutboundCommunicationService outbound,
        IDocumentGenerationService documents,
        ILogger<AutomatedEmailService> logger)
    {
        _sp = sp;
        _outbound = outbound;
        _documents = documents;
        _logger = logger;
    }

    // ── Processing ──────────────────────────────────────────────────────────

    public async Task<int> ProcessDueAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var dueIds = await Db.Set<AutomatedEmail>()
            .Where(e => e.Status == AutomatedEmailStatus.Pending && e.DueAt <= nowUtc)
            .OrderBy(e => e.DueAt)
            .Select(e => e.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var processed = 0;
        foreach (var id in dueIds)
        {
            ct.ThrowIfCancellationRequested();
            if (!await TryClaimAsync(id, nowUtc, ct))
                continue;

            try
            {
                await ProcessOneAsync(id, nowUtc, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Automated email {Id} failed.", id);
                Db.ChangeTracker.Clear();
                var row = await Db.Set<AutomatedEmail>().FirstOrDefaultAsync(e => e.Id == id, ct);
                if (row != null)
                    await FinishAsync(row, row.Attempts < MaxAttempts ? AutomatedEmailStatus.Pending : AutomatedEmailStatus.Failed,
                        $"Error: {ex.Message}", nowUtc, ct, retryAt: nowUtc.AddMinutes(15));
            }

            processed++;
        }

        return processed;
    }

    /// <summary>Marks the row Processing only if it is still Pending, so two app instances never both send it.</summary>
    private async Task<bool> TryClaimAsync(Guid id, DateTime nowUtc, CancellationToken ct)
    {
        if (Db.Database.IsRelational())
        {
            var claimed = await Db.Set<AutomatedEmail>()
                .Where(e => e.Id == id && e.Status == AutomatedEmailStatus.Pending)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(e => e.Status, AutomatedEmailStatus.Processing)
                    .SetProperty(e => e.Attempts, e => e.Attempts + 1)
                    .SetProperty(e => e.UpdatedAt, nowUtc), ct);
            return claimed == 1;
        }

        var row = await Db.Set<AutomatedEmail>().FirstOrDefaultAsync(e => e.Id == id && e.Status == AutomatedEmailStatus.Pending, ct);
        if (row == null) return false;
        row.Status = AutomatedEmailStatus.Processing;
        row.Attempts++;
        row.UpdatedAt = nowUtc;
        await Db.SaveChangesAsync(ct);
        return true;
    }

    private async Task ProcessOneAsync(Guid id, DateTime nowUtc, CancellationToken ct)
    {
        var email = await Db.Set<AutomatedEmail>().FirstAsync(e => e.Id == id, ct);
        var action = await Db.Set<WorkflowEmailAction>()
            .Include(a => a.EmailTemplate)
            .Include(a => a.WorkflowTemplate).ThenInclude(t => t.TriggerEvent)
            .FirstOrDefaultAsync(a => a.Id == email.WorkflowEmailActionId, ct);

        if (action == null || !action.IsActive || !action.WorkflowTemplate.IsActive)
        {
            await FinishAsync(email, AutomatedEmailStatus.Skipped, "The email rule (or its workflow) was turned off or deleted before the send date.", nowUtc, ct);
            return;
        }

        // ── Which records is this about? ────────────────────────────────────
        await ResolveRecordIdsAsync(email, ct);

        Policy? policy = email.PolicyId.HasValue
            ? await Db.Set<Policy>().AsNoTracking().FirstOrDefaultAsync(p => p.Id == email.PolicyId.Value, ct)
            : null;

        if (action.OnlyIfPolicyActive && policy != null && policy.Status != PolicyStatus.Active)
        {
            await FinishAsync(email, AutomatedEmailStatus.Skipped, $"Policy {policy.PolicyNumber} is {policy.Status}, so the email was not sent.", nowUtc, ct);
            return;
        }

        // Subjectivity notices and reminders stop once everything is cleared (WS13a).
        if (policy != null && string.Equals(action.WorkflowTemplate.TriggerEvent?.EventName, WorkflowEventCatalog.SubjectivitiesOpen, StringComparison.OrdinalIgnoreCase))
        {
            var anyOpen = await Db.Set<QuoteUWWriteupCondition>()
                .AnyAsync(c => !c.IsDeleted && !c.Satisfied && c.Writeup.QuoteId == policy.BoundQuoteId && !c.Writeup.IsDeleted, ct);
            if (!anyOpen)
            {
                await FinishAsync(email, AutomatedEmailStatus.Skipped, $"Every subjectivity on {policy.PolicyNumber} was cleared, so the email was not sent.", nowUtc, ct);
                return;
            }
        }

        if (email.PolicyTransactionId.HasValue)
        {
            var transactionStatus = await Db.Set<PolicyTransaction>()
                .Where(t => t.Id == email.PolicyTransactionId.Value)
                .Select(t => (PolicyTransactionStatus?)t.Status)
                .FirstOrDefaultAsync(ct);
            if (transactionStatus.HasValue && DeadTransactionStatuses.Contains(transactionStatus.Value))
            {
                await FinishAsync(email, AutomatedEmailStatus.Skipped, $"The transaction is {transactionStatus.Value}, so the email was not sent.", nowUtc, ct);
                return;
            }
        }

        var submission = email.SubmissionId.HasValue
            ? await Db.Set<Submission>()
                .AsNoTracking()
                .Include(s => s.Insured)
                .FirstOrDefaultAsync(s => s.Id == email.SubmissionId.Value, ct)
            : null;
        if (submission != null)
        {
            // Loaded one by one: the agent and assistant UW are optional and may be missing.
            submission.Underwriter = (await Db.Set<User>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == submission.UnderwriterId, ct))!;
            if (submission.AssistantUWId.HasValue)
                submission.AssistantUW = await Db.Set<User>().AsNoTracking().FirstOrDefaultAsync(u => u.Id == submission.AssistantUWId.Value, ct);
        }
        if (submission?.AgentId != null)
            submission.Agent = await Db.Set<Agent>()
                .AsNoTracking()
                .Include(a => a.Locations).ThenInclude(l => l.Contacts)
                .FirstOrDefaultAsync(a => a.Id == submission.AgentId.Value, ct);

        if (submission == null)
        {
            await FinishAsync(email, AutomatedEmailStatus.Failed, "Could not find the submission behind this record.", nowUtc, ct);
            return;
        }

        // ── Recipients ──────────────────────────────────────────────────────
        var parties = RecipientParties.From(submission);
        var to = ResolveRecipients(action.ToRecipients, parties);
        var cc = ResolveRecipients(action.CcRecipients, parties);
        var replyTo = ResolveRecipients(string.IsNullOrWhiteSpace(action.ReplyTo) ? "Underwriter" : action.ReplyTo, parties);
        var notes = to.Missing.Concat(cc.Missing).Select(m => $"No email address for {m}.").ToList();

        if (to.Addresses.Count == 0)
        {
            await FinishAsync(email, AutomatedEmailStatus.Failed, string.Join(" ", notes.DefaultIfEmpty("No recipients.")), nowUtc, ct);
            return;
        }

        var senderUserId = submission.UnderwriterId != Guid.Empty ? submission.UnderwriterId : action.CreatedById ?? Guid.Empty;

        // ── Attachments ─────────────────────────────────────────────────────
        var attachmentIds = new List<Guid>();
        foreach (var templateId in action.AttachmentTemplateIds.Distinct())
        {
            var generated = await GenerateAttachmentAsync(templateId, email, senderUserId);
            if (!generated.IsSuccess)
            {
                await FinishAsync(email, AutomatedEmailStatus.Failed,
                    $"Could not generate an attachment: {generated.ErrorMessage}", nowUtc, ct);
                return;
            }
            attachmentIds.Add(generated.Value);
        }

        foreach (var typeName in action.AttachExistingDocumentTypes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<DocumentType>(typeName, ignoreCase: true, out var docType))
                continue;
            var existing = await FindLatestDocumentAsync(docType, email, ct);
            if (existing.HasValue)
                attachmentIds.Add(existing.Value);
            else
                notes.Add($"No {typeName} document was on file to attach.");
        }

        // ── Create the email on the record ──────────────────────────────────
        var (commEntityType, commEntityId) = email.PolicyId.HasValue
            ? (OutboundCommunicationEntityType.Policy, email.PolicyId.Value)
            : email.QuoteId.HasValue
                ? (OutboundCommunicationEntityType.Quote, email.QuoteId.Value)
                : (OutboundCommunicationEntityType.Submission, submission.Id);

        var draft = await _outbound.CreateDraftAsync(new OutboundCommunicationCreateDto
        {
            EntityType = commEntityType,
            EntityId = commEntityId,
            PolicyTransactionId = email.PolicyTransactionId,
            Purpose = action.Purpose,
            TemplateId = action.EmailTemplateId,
            ToAddress = string.Join("; ", to.Addresses.Select(a => a.Address)),
            ToName = to.Addresses.Count == 1 ? to.Addresses[0].Name : null,
            CcAddresses = cc.Addresses.Count == 0 ? null : string.Join("; ", cc.Addresses.Select(a => a.Address)),
            FromAddress = replyTo.Addresses.FirstOrDefault()?.Address ?? submission.Underwriter?.Email ?? string.Empty,
            FromName = replyTo.Addresses.FirstOrDefault()?.Name,
            SenderType = OutboundCommunicationSenderType.System,
            Subject = string.IsNullOrWhiteSpace(action.EmailTemplate.SubjectTemplate) ? action.Name : string.Empty,
            BodyHtml = string.Empty,
            AttachmentIds = attachmentIds.Distinct().ToList(),
        }, senderUserId);

        if (!draft.IsSuccess || draft.Value == null)
        {
            await FinishAsync(email, AutomatedEmailStatus.Failed, $"Could not create the email: {draft.ErrorMessage}", nowUtc, ct);
            return;
        }

        email.OutboundCommunicationId = draft.Value.Id;

        if (action.SendMode == WorkflowEmailSendMode.Draft)
        {
            notes.Insert(0, "Draft created for review.");
            await FinishAsync(email, AutomatedEmailStatus.DraftCreated, string.Join(" ", notes), nowUtc, ct);
            return;
        }

        var sent = await _outbound.SendAsync(draft.Value.Id, senderUserId);
        if (!sent.IsSuccess)
        {
            notes.Insert(0, $"Send failed: {sent.ErrorMessage} The email was kept on the record and can be resent from there.");
            await FinishAsync(email, AutomatedEmailStatus.Failed, string.Join(" ", notes), nowUtc, ct);
            return;
        }

        await FinishAsync(email, AutomatedEmailStatus.Sent, notes.Count == 0 ? null : string.Join(" ", notes), nowUtc, ct);
    }

    private async Task FinishAsync(AutomatedEmail email, AutomatedEmailStatus status, string? note, DateTime nowUtc, CancellationToken ct, DateTime? retryAt = null)
    {
        email.Status = status;
        email.Note = note?.Length > 2000 ? note[..2000] : note;
        email.UpdatedAt = nowUtc;
        if (status == AutomatedEmailStatus.Pending)
            email.DueAt = retryAt ?? nowUtc;
        else
            email.ProcessedAt = nowUtc;
        await Db.SaveChangesAsync(ct);
    }

    /// <summary>Fills in the policy / transaction / quote / submission the event didn't carry
    /// (a bind fires on the quote; the policy and its first transaction exist by the time we run).</summary>
    private async Task ResolveRecordIdsAsync(AutomatedEmail email, CancellationToken ct)
    {
        if (!email.PolicyId.HasValue && email.PolicyTransactionId.HasValue)
            email.PolicyId = await Db.Set<PolicyTransaction>()
                .Where(t => t.Id == email.PolicyTransactionId.Value)
                .Select(t => (Guid?)t.PolicyId)
                .FirstOrDefaultAsync(ct);

        if (!email.PolicyId.HasValue && email.QuoteId.HasValue)
            email.PolicyId = await Db.Set<Policy>()
                .Where(p => p.BoundQuoteId == email.QuoteId.Value)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync(ct);

        if (email.PolicyId.HasValue)
        {
            var policy = await Db.Set<Policy>()
                .Where(p => p.Id == email.PolicyId.Value)
                .Select(p => new { p.BoundQuoteId, p.SubmissionId })
                .FirstOrDefaultAsync(ct);
            if (policy != null)
            {
                email.QuoteId ??= policy.BoundQuoteId;
                email.SubmissionId ??= policy.SubmissionId;
            }

            if (!email.PolicyTransactionId.HasValue && email.EntityType == TaskEntityType.Quote)
                email.PolicyTransactionId = await Db.Set<PolicyTransaction>()
                    .Where(t => t.PolicyId == email.PolicyId.Value)
                    .OrderBy(t => t.CreatedAt)
                    .Select(t => (Guid?)t.Id)
                    .FirstOrDefaultAsync(ct);
        }

        if (!email.SubmissionId.HasValue && email.QuoteId.HasValue)
            email.SubmissionId = await Db.Set<Quote>()
                .Where(q => q.Id == email.QuoteId.Value)
                .Select(q => (Guid?)q.SubmissionId)
                .FirstOrDefaultAsync(ct);
    }

    private async Task<Result<Guid>> GenerateAttachmentAsync(Guid templateId, AutomatedEmail email, Guid userId)
    {
        var templateName = await Db.Set<DocumentTemplate>()
            .Where(t => t.Id == templateId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync();
        if (templateName == null)
            return Result<Guid>.Failure("NOT_FOUND", "An attachment template no longer exists.");

        var docType = GuessDocumentType(templateName);
        Result<GeneratedDocumentDto> result;
        if (email.PolicyId.HasValue && email.PolicyTransactionId.HasValue)
            result = await _documents.GenerateForPolicyTransactionAsync(templateId, email.PolicyId.Value, email.PolicyTransactionId.Value, docType, userId);
        else if (email.PolicyId.HasValue)
            result = await _documents.GenerateAsync(templateId, TemplateEntityType.Policy, email.PolicyId.Value, docType, userId);
        else if (email.QuoteId.HasValue)
            result = await _documents.GenerateAsync(templateId, TemplateEntityType.Quote, email.QuoteId.Value, docType, userId);
        else
            result = await _documents.GenerateAsync(templateId, TemplateEntityType.Submission, email.SubmissionId!.Value, docType, userId);

        return result.IsSuccess && result.Value != null
            ? Result<Guid>.Success(result.Value.Attachment.Id)
            : Result<Guid>.Failure(result.ErrorCode ?? "GENERATION_FAILED", $"{templateName}: {result.ErrorMessage}");
    }

    private async Task<Guid?> FindLatestDocumentAsync(DocumentType docType, AutomatedEmail email, CancellationToken ct)
    {
        var query = Db.Set<Attachment>().Where(a => a.DocumentType == docType && !a.IsDeleted);
        if (email.PolicyTransactionId.HasValue)
        {
            var onTransaction = await query
                .Where(a => a.PolicyTransactionId == email.PolicyTransactionId.Value)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
            if (onTransaction.HasValue) return onTransaction;
        }
        if (email.QuoteId.HasValue)
            return await query
                .Where(a => a.QuoteId == email.QuoteId.Value)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
        return null;
    }

    public static DocumentType GuessDocumentType(string templateName)
    {
        var name = templateName.ToLowerInvariant();
        if (name.Contains("invoice")) return DocumentType.Invoice;
        if (name.Contains("binder")) return DocumentType.Binder;
        if (name.Contains("certificate")) return DocumentType.CertificateOfInsurance;
        if (name.Contains("endorse")) return DocumentType.Endorsement;
        if (name.Contains("cancel") || name.Contains("non-renew") || name.Contains("nonrenew")) return DocumentType.CancellationNonRenewal;
        if (name.Contains("dec")) return DocumentType.DeclarationsPage;
        return DocumentType.Correspondence;
    }

    // ── Recipients ──────────────────────────────────────────────────────────

    public sealed record EmailAddress(string Address, string? Name);

    public sealed record RecipientParties(EmailAddress? Agent, EmailAddress? Underwriter, EmailAddress? AssistantUW, EmailAddress? Insured)
    {
        public static RecipientParties From(Submission s)
        {
            EmailAddress? agent = null;
            if (s.Agent != null)
            {
                if (!string.IsNullOrWhiteSpace(s.Agent.Email))
                    agent = new(s.Agent.Email.Trim(), s.Agent.Name);
                else
                {
                    var contact = s.Agent.Locations
                        .Where(l => !l.IsDeleted)
                        .OrderByDescending(l => l.IsPrimary)
                        .SelectMany(l => l.Contacts.Where(c => !c.IsDeleted && !string.IsNullOrWhiteSpace(c.Email)).OrderByDescending(c => c.IsPrimary))
                        .FirstOrDefault();
                    if (contact != null)
                        agent = new(contact.Email!.Trim(), $"{contact.FirstName} {contact.LastName}".Trim());
                }
            }

            return new RecipientParties(
                agent,
                User(s.Underwriter),
                User(s.AssistantUW),
                string.IsNullOrWhiteSpace(s.Insured?.Email) ? null : new(s.Insured.Email.Trim(), s.Insured.DisplayName));
        }

        private static EmailAddress? User(User? u) =>
            u == null || string.IsNullOrWhiteSpace(u.Email) ? null : new(u.Email.Trim(), u.FullName);
    }

    public sealed record ResolvedRecipients(List<EmailAddress> Addresses, List<string> Missing);

    /// <summary>The recipient tokens an email action can use (besides a literal address).</summary>
    public static readonly IReadOnlyList<string> RecipientTokens = ["Agent", "Underwriter", "AssistantUW", "Insured"];

    /// <summary>
    /// Turns "Agent; Underwriter, ops@example.com" into addresses. Tokens with no address on
    /// record (or unknown tokens) are reported in <see cref="ResolvedRecipients.Missing"/>.
    /// </summary>
    public static ResolvedRecipients ResolveRecipients(string? spec, RecipientParties parties)
    {
        var addresses = new List<EmailAddress>();
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(spec))
            return new(addresses, missing);

        foreach (var token in spec.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            EmailAddress? found;
            if (token.Contains('@'))
                found = new(token, null);
            else
            {
                found = token.Replace(" ", "").ToLowerInvariant() switch
                {
                    "agent" or "agentid" => parties.Agent,
                    "underwriter" or "underwriterid" or "uw" => parties.Underwriter,
                    "assistantuw" or "assistantuwid" or "assistantunderwriter" or "auw" => parties.AssistantUW,
                    "insured" => parties.Insured,
                    _ => null,
                };
                if (found == null)
                {
                    missing.Add(token);
                    continue;
                }
            }

            if (!addresses.Any(a => string.Equals(a.Address, found.Address, StringComparison.OrdinalIgnoreCase)))
                addresses.Add(found);
        }

        return new(addresses, missing);
    }

    /// <summary>Returns an error for a recipient spec with a token that is neither known nor an address.</summary>
    public static string? ValidateRecipientSpec(string? spec, bool required)
    {
        var tokens = (spec ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (required && tokens.Length == 0)
            return "At least one recipient is required.";
        var everyone = new RecipientParties(new("a@x", null), new("u@x", null), new("w@x", null), new("i@x", null));
        var bad = ResolveRecipients(spec, everyone).Missing;
        return bad.Count == 0
            ? null
            : $"Unknown recipient '{string.Join("', '", bad)}'. Use {string.Join(", ", RecipientTokens)} or an email address.";
    }

    // ── Admin ───────────────────────────────────────────────────────────────

    public Task<List<AutomatedEmailDto>> GetAsync(AutomatedEmailStatus? status, Guid? policyId, int take = 200)
        => QueryAsync(status, policyId, null, take);

    private async Task<List<AutomatedEmailDto>> QueryAsync(AutomatedEmailStatus? status, Guid? policyId, Guid? id, int take)
    {
        var query = Db.Set<AutomatedEmail>().AsNoTracking();
        if (id.HasValue) query = query.Where(e => e.Id == id.Value);
        if (status.HasValue) query = query.Where(e => e.Status == status.Value);
        if (policyId.HasValue) query = query.Where(e => e.PolicyId == policyId.Value);

        var rows = await query
            .OrderBy(e => e.Status == AutomatedEmailStatus.Pending ? 0 : 1)
            .ThenByDescending(e => e.Status == AutomatedEmailStatus.Pending ? DateTime.MinValue : e.UpdatedAt)
            .ThenBy(e => e.DueAt)
            .Take(Math.Clamp(take, 1, 1000))
            .Select(e => new
            {
                Email = e,
                ActionName = e.WorkflowEmailAction.Name,
                TemplateName = e.WorkflowEmailAction.WorkflowTemplate.Name,
                e.WorkflowEmailAction.SendMode,
                CommStatus = e.OutboundCommunication == null ? (OutboundCommunicationStatus?)null : e.OutboundCommunication.Status,
                Subject = e.OutboundCommunication == null ? null : e.OutboundCommunication.Subject,
                To = e.OutboundCommunication == null ? null : e.OutboundCommunication.ToAddress,
            })
            .ToListAsync();

        var policyIds = rows.Where(r => r.Email.PolicyId.HasValue).Select(r => r.Email.PolicyId!.Value).Distinct().ToList();
        var numbers = await Db.Set<Policy>()
            .Where(p => policyIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PolicyNumber })
            .ToDictionaryAsync(p => p.Id, p => p.PolicyNumber);

        return rows.Select(r => new AutomatedEmailDto
        {
            Id = r.Email.Id,
            WorkflowEmailActionId = r.Email.WorkflowEmailActionId,
            ActionName = r.ActionName,
            WorkflowTemplateName = r.TemplateName,
            SendMode = r.SendMode,
            EventName = r.Email.EventName,
            EntityType = r.Email.EntityType,
            EntityId = r.Email.EntityId,
            PolicyId = r.Email.PolicyId,
            PolicyNumber = r.Email.PolicyId.HasValue && numbers.TryGetValue(r.Email.PolicyId.Value, out var n) ? n : null,
            PolicyTransactionId = r.Email.PolicyTransactionId,
            DueAt = r.Email.DueAt,
            Status = r.Email.Status,
            Attempts = r.Email.Attempts,
            ProcessedAt = r.Email.ProcessedAt,
            Note = r.Email.Note,
            OutboundCommunicationId = r.Email.OutboundCommunicationId,
            CommunicationStatus = r.CommStatus,
            Subject = r.Subject,
            ToAddress = r.To,
            CreatedAt = r.Email.CreatedAt,
        }).ToList();
    }

    public async Task<Result<AutomatedEmailDto>> CancelAsync(Guid id)
    {
        var email = await Db.Set<AutomatedEmail>().FirstOrDefaultAsync(e => e.Id == id);
        if (email == null) return Result<AutomatedEmailDto>.Failure("NOT_FOUND", "Automated email not found.");
        if (email.Status is not (AutomatedEmailStatus.Pending or AutomatedEmailStatus.Failed))
            return Result<AutomatedEmailDto>.Failure("NOT_CANCELLABLE", $"A {email.Status} email can't be cancelled here. Cancel a draft from the policy.");

        email.Status = AutomatedEmailStatus.Cancelled;
        email.ProcessedAt = DateTime.UtcNow;
        email.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return await SingleAsync(id);
    }

    public async Task<Result<AutomatedEmailDto>> RetryAsync(Guid id)
    {
        var email = await Db.Set<AutomatedEmail>().FirstOrDefaultAsync(e => e.Id == id);
        if (email == null) return Result<AutomatedEmailDto>.Failure("NOT_FOUND", "Automated email not found.");
        if (email.Status is not (AutomatedEmailStatus.Failed or AutomatedEmailStatus.Skipped or AutomatedEmailStatus.Cancelled))
            return Result<AutomatedEmailDto>.Failure("NOT_RETRYABLE", $"A {email.Status} email can't be retried.");
        if (email.OutboundCommunicationId.HasValue)
            return Result<AutomatedEmailDto>.Failure("ALREADY_BUILT", "This email was already built. Resend it from the policy's Communications.");

        var now = DateTime.UtcNow;
        email.Status = AutomatedEmailStatus.Pending;
        email.DueAt = now;
        email.Attempts = 0;
        email.ProcessedAt = null;
        email.Note = "Retried by an admin.";
        email.UpdatedAt = now;
        await Db.SaveChangesAsync();
        return await SingleAsync(id);
    }

    private async Task<Result<AutomatedEmailDto>> SingleAsync(Guid id)
    {
        var dto = (await QueryAsync(null, null, id, 1)).FirstOrDefault();
        return dto == null
            ? Result<AutomatedEmailDto>.Failure("NOT_FOUND", "Automated email not found.")
            : Result<AutomatedEmailDto>.Success(dto);
    }
}
