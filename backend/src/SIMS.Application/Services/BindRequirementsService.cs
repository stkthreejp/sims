using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class BindRequirementsService : IBindRequirementsService
{
    /// <summary>Days after bind that an open subjectivity with no due date of its own is due.</summary>
    public const int DefaultSubjectivityDueDays = 30;

    private readonly DbContext _db;
    private readonly IQuoteChecklistService _checklist;

    public BindRequirementsService(DbContext db, IQuoteChecklistService checklist)
    {
        _db = db;
        _checklist = checklist;
    }

    public async Task<BindRequirementsDto> EvaluateAsync(Guid quoteId, DateOnly bindDate, CancellationToken ct = default)
    {
        var issues = new List<BindRequirementIssueDto>();

        var quote = await _db.Set<Quote>()
            .AsNoTracking()
            .Include(q => q.Submission).ThenInclude(s => s.Insured)
            .Include(q => q.Submission).ThenInclude(s => s.Agent)
            .FirstOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted, ct);
        if (quote is null)
            return new BindRequirementsDto(false, false, [new("NOT_FOUND", "Quote", "Quote", "Quote not found.", false)]);

        // 1. Bind-stage blocker checklist items (M5).
        var checklist = await _checklist.GetForQuoteAsync(quoteId, UserAccessScope.All(Guid.Empty), [UnderwritingControlStage.Bind]);
        if (checklist.IsSuccess)
        {
            foreach (var item in checklist.Value!.Where(i => i.IsBlocker && !i.IsCompleted).OrderBy(i => i.SortOrder))
                issues.Add(new("CHECKLIST_INCOMPLETE", "Checklist", item.Label, $"Checklist item \"{item.Label}\" is not complete.", true));
        }

        // 2. Required quote conditions (subjectivities) that are not yet satisfied.
        foreach (var condition in await OpenConditionsQuery(quoteId).Where(c => c.Required).OrderBy(c => c.SortOrder).ToListAsync(ct))
            issues.Add(new("SUBJECTIVITY_OPEN", "Subjectivity", condition.Text, $"Required subjectivity \"{condition.Text}\" is not cleared.", true));

        // 3. Producer licensing: the agent must hold a current license for the risk state.
        var state = (quote.Submission?.Insured?.State ?? string.Empty).Trim().ToUpperInvariant();
        if (quote.Submission?.AgentId is Guid agentId)
        {
            var agentName = quote.Submission.Agent?.AgencyName ?? quote.Submission.Agent?.Name ?? "The agent";
            var licenses = await _db.Set<AgentComplianceDoc>()
                .AsNoTracking()
                .Where(d => d.AgentId == agentId && !d.IsDeleted
                    && d.DocType == AgentComplianceDocType.StateLicense
                    && d.LicenseState != null && d.LicenseState.ToUpper() == state)
                .ToListAsync(ct);
            if (string.IsNullOrWhiteSpace(state))
                issues.Add(new("RISK_STATE_REQUIRED", "License", "Risk state", "The insured has no state, so the agent's license can't be checked.", false));
            else if (licenses.Count == 0)
                issues.Add(new("AGENT_LICENSE_MISSING", "License", $"{state} agent license",
                    $"{agentName} has no {state} license on file. Add it on the agent's Compliance tab before binding.", false));
            else if (licenses.All(l => l.ExpirationDate.HasValue && l.ExpirationDate.Value < bindDate))
            {
                var latest = licenses.Max(l => l.ExpirationDate)!.Value;
                issues.Add(new("AGENT_LICENSE_EXPIRED", "License", $"{state} agent license",
                    $"{agentName}'s {state} license expired on {latest:MM/dd/yyyy}. Update it on the agent's Compliance tab before binding.", false));
            }
        }

        // 4. Surplus-lines broker license referenced by the state's SL setup must be current.
        if (!string.IsNullOrWhiteSpace(state))
        {
            var candidates = await _db.Set<SurplusLinesStateSetup>()
                .AsNoTracking()
                .Include(s => s.CompanyLicense)
                .Where(s => s.IsActive && !s.IsDeleted)
                .ToListAsync(ct);
            var setup = SurplusLinesSetupResolver.Resolve(candidates, state, quote.ProgramId, quote.CarrierId, quote.LineOfBusiness, bindDate);
            // Diligent effort (WS12): where the state requires it, the declinations / diligent-search
            // evidence must be on the submission before binding. No bind-subject-to: it is a
            // pre-placement requirement for a surplus lines risk.
            if (setup is { DiligentSearchRequired: true } && quote.SubmissionId != Guid.Empty)
            {
                var hasEvidence = await _db.Set<Attachment>()
                    .AsNoTracking()
                    .AnyAsync(a => a.SubmissionId == quote.SubmissionId && !a.IsDeleted
                        && a.DocumentType == DocumentType.DiligentEffort, ct);
                if (!hasEvidence)
                    issues.Add(new("DILIGENT_EFFORT_MISSING", "SurplusLines", $"{state} diligent effort",
                        $"{state} requires diligent effort for surplus lines placements. Upload the diligent effort / declinations on the submission's Documents tab (type \"Diligent Effort\") before binding."
                        + (string.IsNullOrWhiteSpace(setup.DiligentSearchNotes) ? "" : $" State notes: {setup.DiligentSearchNotes}"), false));
            }

            var brokerLicense = setup?.CompanyLicense;
            if (brokerLicense is not null && (!brokerLicense.IsActive || brokerLicense.IsDeleted
                || (brokerLicense.ExpirationDate.HasValue && brokerLicense.ExpirationDate.Value < bindDate)))
            {
                issues.Add(new("SL_BROKER_LICENSE_EXPIRED", "License", $"{state} surplus lines license",
                    $"The {state} surplus lines license for {brokerLicense.HolderName} ({brokerLicense.LicenseNumber}) is not current. Renew it in Admin > Company Licenses before binding.", false));
            }
        }

        var hardBlocks = issues.Any(i => !i.CanBindSubjectTo);
        return new BindRequirementsDto(issues.Count == 0, !hardBlocks && issues.Count > 0, issues);
    }

    public async Task<(int OpenCount, DateOnly? EarliestDueDate)> StampOpenSubjectivitiesAtBindAsync(Guid quoteId, DateOnly bindDate, CancellationToken ct = default)
    {
        var open = await OpenConditionsQuery(quoteId).ToListAsync(ct);
        if (open.Count == 0)
            return (0, null);

        foreach (var condition in open.Where(c => c.DueDate == null))
        {
            condition.DueDate = bindDate.AddDays(DefaultSubjectivityDueDays);
            condition.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return (open.Count, open.Min(c => c.DueDate));
    }

    public async Task<int> CountOpenSubjectivitiesAsync(Guid quoteId, CancellationToken ct = default)
        => await OpenConditionsQuery(quoteId).CountAsync(ct);

    public async Task<Result<List<SubjectivityDto>>> GetSubjectivitiesAsync(Guid quoteId, UserAccessScope access, CancellationToken ct = default)
    {
        if (!await _db.Set<Quote>().ForAccessScope(access).AnyAsync(q => q.Id == quoteId, ct))
            return Result<List<SubjectivityDto>>.Failure("NOT_FOUND", "Quote not found.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await ConditionsQuery(quoteId).OrderBy(c => c.SortOrder).ToListAsync(ct);
        return Result<List<SubjectivityDto>>.Success(rows.Select(c => Map(c, quoteId, today)).ToList());
    }

    public async Task<Result<SubjectivityDto>> UpdateClearanceAsync(
        Guid quoteId,
        Guid subjectivityId,
        UpdateSubjectivityClearanceRequest request,
        Guid userId,
        string userName,
        UserAccessScope access,
        CancellationToken ct = default)
    {
        if (!await _db.Set<Quote>().ForAccessScope(access).AnyAsync(q => q.Id == quoteId, ct))
            return Result<SubjectivityDto>.Failure("NOT_FOUND", "Quote not found.");

        var condition = await ConditionsQuery(quoteId).FirstOrDefaultAsync(c => c.Id == subjectivityId, ct);
        if (condition is null)
            return Result<SubjectivityDto>.Failure("NOT_FOUND", "Subjectivity not found.");

        if (request.Satisfied != condition.Satisfied)
        {
            condition.Satisfied = request.Satisfied;
            condition.SatisfiedAt = request.Satisfied ? DateTime.UtcNow : null;
            condition.SatisfiedById = request.Satisfied ? userId : null;
            condition.SatisfiedByName = request.Satisfied ? userName : null;
        }
        if (request.Note is not null)
            condition.ClearanceNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (request.DueDate.HasValue)
            condition.DueDate = request.DueDate;
        condition.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Result<SubjectivityDto>.Success(Map(condition, quoteId, DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    public async Task<IReadOnlyList<OpenSubjectivityReportRowDto>> GetOpenSubjectivitiesReportAsync(DateOnly asOf, CancellationToken ct = default)
    {
        var rows = await (
            from c in _db.Set<QuoteUWWriteupCondition>().AsNoTracking()
            join w in _db.Set<QuoteUWWriteup>().AsNoTracking() on c.WriteupId equals w.Id
            join p in _db.Set<Policy>().AsNoTracking() on w.QuoteId equals p.BoundQuoteId
            where !c.IsDeleted && !c.Satisfied && !w.IsDeleted && !p.IsDeleted && p.Status == PolicyStatus.Active
            select new
            {
                PolicyId = p.Id,
                p.PolicyNumber,
                Insured = p.Submission.Insured,
                AgentName = p.Submission.Agent != null ? (p.Submission.Agent.AgencyName ?? p.Submission.Agent.Name) : null,
                p.EffectiveDate,
                QuoteId = w.QuoteId,
                ConditionId = c.Id,
                c.Text,
                c.Required,
                c.DueDate,
            }).ToListAsync(ct);

        return rows
            .Select(r => new OpenSubjectivityReportRowDto(
                r.PolicyId, r.PolicyNumber, r.Insured.DisplayName, r.AgentName, r.EffectiveDate, r.QuoteId, r.ConditionId,
                r.Text, r.Required, r.DueDate,
                r.DueDate.HasValue && r.DueDate.Value < asOf ? asOf.DayNumber - r.DueDate.Value.DayNumber : null))
            .OrderByDescending(r => r.DaysOverdue ?? -1)
            .ThenBy(r => r.DueDate)
            .ThenBy(r => r.PolicyNumber)
            .ToList();
    }

    private IQueryable<QuoteUWWriteupCondition> ConditionsQuery(Guid quoteId) =>
        _db.Set<QuoteUWWriteupCondition>()
            .Where(c => !c.IsDeleted && c.Writeup.QuoteId == quoteId && !c.Writeup.IsDeleted);

    private IQueryable<QuoteUWWriteupCondition> OpenConditionsQuery(Guid quoteId) =>
        ConditionsQuery(quoteId).Where(c => !c.Satisfied);

    private static SubjectivityDto Map(QuoteUWWriteupCondition c, Guid quoteId, DateOnly today) => new(
        c.Id, quoteId, c.Text, c.Required, c.Satisfied, c.DueDate,
        !c.Satisfied && c.DueDate.HasValue && c.DueDate.Value < today,
        c.SatisfiedAt, c.SatisfiedByName, c.ClearanceNote, c.SortOrder);
}
