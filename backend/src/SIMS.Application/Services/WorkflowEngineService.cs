using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SIMS.Application.Services;

public class WorkflowEngineService : IWorkflowEngineService
{
    private readonly IServiceProvider _sp;
    private readonly IDueDateFormulaService _formulaService;
    private readonly ILogger<WorkflowEngineService> _logger;

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    // Friendly assignee names (role names / legacy templates) → context keys.
    private static readonly IReadOnlyDictionary<string, string> AssigneeAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Underwriter"] = "UnderwriterId",
            ["AssistantUW"] = "AssistantUWId",
            ["Assistant UW"] = "AssistantUWId",
            ["Assistant Underwriter"] = "AssistantUWId",
            ["Agent"] = "AgentId",
        };

    private static readonly TaskInstanceStatus[] OpenStatuses =
        [TaskInstanceStatus.Open, TaskInstanceStatus.InProgress, TaskInstanceStatus.Blocked];

    public WorkflowEngineService(
        IServiceProvider sp,
        IDueDateFormulaService formulaService,
        ILogger<WorkflowEngineService> logger)
    {
        _sp = sp;
        _formulaService = formulaService;
        _logger = logger;
    }

    public async Task FireEventAsync(
        string eventName,
        TaskEntityType entityType,
        Guid entityId,
        Dictionary<string, object> context)
    {
        // Task automation must never break the business action that fired the event.
        try
        {
            await FireEventCoreAsync(eventName, entityType, entityId, context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "WorkflowEngine: event '{EventName}' for {EntityType} {EntityId} failed — no tasks created.",
                eventName, entityType, entityId);
            DetachPendingTaskInstances();
        }
    }

    private async Task FireEventCoreAsync(
        string eventName,
        TaskEntityType entityType,
        Guid entityId,
        Dictionary<string, object> context)
    {
        // 1. Resolve the SystemEvent (unique index on EventName)
        var systemEvent = await Db.Set<SystemEvent>()
            .FirstOrDefaultAsync(e => e.EventName == eventName);

        if (systemEvent == null)
        {
            _logger.LogWarning(
                "WorkflowEngine: no SystemEvent registered for '{EventName}' — skipping. Add it to WorkflowEventCatalog.",
                eventName);
            return;
        }

        // 2. Find all active WorkflowTemplates for this event + entity type
        var templates = await Db.Set<WorkflowTemplate>()
            .Where(t => t.TriggerEventId == systemEvent.Id
                     && t.EntityType == entityType
                     && t.IsActive)
            .Include(t => t.Steps)
                .ThenInclude(s => s.TaskType)
            .Include(t => t.EmailActions)
            .ToListAsync();

        if (templates.Count == 0)
        {
            _logger.LogDebug(
                "WorkflowEngine: no active templates for event '{EventName}' / {EntityType}.",
                eventName, entityType);
            return;
        }

        // 3. Full context: what the record looks like now, overlaid with what the caller passed
        var now = DateTime.UtcNow;
        var fullContext = await BuildFullContextAsync(entityType, entityId, context, now);

        var rootSteps = templates
            .SelectMany(t => t.Steps.Where(s => s.DependsOnStepId == null).OrderBy(s => s.StepOrder))
            .ToList();

        await CreateInstancesAsync(rootSteps, entityType, entityId, fullContext, now,
            $"Created by WorkflowEngine for event '{eventName}'");

        var emailActions = templates
            .SelectMany(t => t.EmailActions.Where(a => a.IsActive && !a.IsDeleted))
            .OrderBy(a => a.StepOrder)
            .ToList();
        if (emailActions.Count > 0)
            await QueueEmailsAsync(eventName, emailActions, entityType, entityId, fullContext, now);
    }

    // ── Email actions ────────────────────────────────────────────────────────

    /// <summary>
    /// Queues one <see cref="AutomatedEmail"/> per matching email action. Nothing is built or sent
    /// here: the background job does that once the email is due, after the business action that
    /// fired the event has been saved. A failure here never affects the tasks already created.
    /// </summary>
    private async Task QueueEmailsAsync(
        string eventName,
        IReadOnlyList<WorkflowEmailAction> actions,
        TaskEntityType entityType,
        Guid entityId,
        Dictionary<string, object> context,
        DateTime now)
    {
        try
        {
            var dateContext = BuildDateContext(context);
            var actionIds = actions.Select(a => a.Id).ToList();
            var existing = await Db.Set<AutomatedEmail>()
                .Where(e => e.EntityId == entityId
                         && actionIds.Contains(e.WorkflowEmailActionId)
                         && e.Status != AutomatedEmailStatus.Cancelled)
                .Select(e => new { e.WorkflowEmailActionId, e.DueAt })
                .ToListAsync();

            var queued = new List<AutomatedEmail>();
            foreach (var action in actions)
            {
                if (!EvaluateCondition(action.TriggerCondition, context, out var conditionError))
                {
                    if (conditionError != null)
                        _logger.LogWarning(
                            "WorkflowEngine: email action {ActionId} condition '{Condition}' is invalid ({Error}) — skipped.",
                            action.Id, action.TriggerCondition, conditionError);
                    continue;
                }

                var email = new AutomatedEmail
                {
                    WorkflowEmailActionId = action.Id,
                    EventName = eventName,
                    EntityType = entityType,
                    EntityId = entityId,
                    PolicyId = ContextGuid(context, "PolicyId"),
                    PolicyTransactionId = entityType == TaskEntityType.PolicyTransaction ? entityId : ContextGuid(context, "PolicyTransactionId"),
                    QuoteId = entityType == TaskEntityType.Quote ? entityId : ContextGuid(context, "QuoteId"),
                    SubmissionId = entityType == TaskEntityType.Submission ? entityId : ContextGuid(context, "SubmissionId"),
                    DueAt = now,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                if (!string.IsNullOrWhiteSpace(action.SendDateFormula))
                {
                    var result = await _formulaService.EvaluateAsync(action.SendDateFormula, dateContext);
                    if (!result.IsSuccess)
                    {
                        email.Status = AutomatedEmailStatus.Failed;
                        email.ProcessedAt = now;
                        email.Note = $"Send date formula '{action.SendDateFormula}' could not be worked out: {result.ErrorMessage}";
                    }
                    else
                    {
                        var sendDate = result.Value.Date;
                        email.DueAt = DateTime.SpecifyKind(sendDate, DateTimeKind.Utc).AddHours(AutomatedEmailSchedule.SendHourUtc);
                        if (sendDate < now.Date)
                        {
                            email.Status = AutomatedEmailStatus.Skipped;
                            email.ProcessedAt = now;
                            email.Note = $"Send date {sendDate:MM/dd/yyyy} had already passed when '{eventName}' fired.";
                        }
                    }
                }

                if (existing.Any(e => e.WorkflowEmailActionId == action.Id && e.DueAt.Date == email.DueAt.Date)
                    || queued.Any(e => e.WorkflowEmailActionId == action.Id && e.DueAt.Date == email.DueAt.Date))
                {
                    _logger.LogDebug(
                        "WorkflowEngine: email action {ActionId} already queued for {EntityId} on {Date:d} — skipping.",
                        action.Id, entityId, email.DueAt);
                    continue;
                }

                queued.Add(email);
                _logger.LogInformation(
                    "WorkflowEngine: queued email '{Action}' for {EntityType} {EntityId}, due {DueAt:u} ({Status}).",
                    action.Name, entityType, entityId, email.DueAt, email.Status);
            }

            if (queued.Count == 0)
                return;

            Db.Set<AutomatedEmail>().AddRange(queued);
            await Db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "WorkflowEngine: queuing emails for event '{EventName}' on {EntityType} {EntityId} failed.",
                eventName, entityType, entityId);
            try
            {
                foreach (var entry in Db.ChangeTracker.Entries<AutomatedEmail>()
                             .Where(e => e.State == EntityState.Added).ToList())
                    entry.State = EntityState.Detached;
            }
            catch
            {
                // best effort
            }
        }
    }

    private static Guid? ContextGuid(Dictionary<string, object> context, string key) =>
        context.TryGetValue(key, out var value)
            ? value switch
            {
                Guid g when g != Guid.Empty => g,
                string s when Guid.TryParse(s, out var parsed) => parsed,
                _ => null,
            }
            : null;

    public async Task FireStepCompletedAsync(
        Guid completedStepId,
        TaskEntityType entityType,
        Guid entityId,
        Dictionary<string, object> context)
    {
        try
        {
            var dependentSteps = await Db.Set<WorkflowStep>()
                .Where(s => s.DependsOnStepId == completedStepId)
                .Include(s => s.TaskType)
                .OrderBy(s => s.StepOrder)
                .ToListAsync();

            if (dependentSteps.Count == 0)
                return;

            var now = DateTime.UtcNow;
            var fullContext = await BuildFullContextAsync(entityType, entityId, context, now);

            await CreateInstancesAsync(dependentSteps, entityType, entityId, fullContext, now,
                $"Created by WorkflowEngine: dependent step of {completedStepId}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "WorkflowEngine: dependent steps of {StepId} for {EntityType} {EntityId} failed — no tasks created.",
                completedStepId, entityType, entityId);
            DetachPendingTaskInstances();
        }
    }

    private async Task CreateInstancesAsync(
        IReadOnlyList<WorkflowStep> steps,
        TaskEntityType entityType,
        Guid entityId,
        Dictionary<string, object> context,
        DateTime now,
        string auditNote)
    {
        if (steps.Count == 0)
            return;

        var dateContext = BuildDateContext(context);

        // Steps that already have an open task on this record are not created again
        // (e.g. a quote bouncing Quoted → Draft → Quoted).
        var stepIds = steps.Select(s => s.Id).ToList();
        var alreadyOpen = (await Db.Set<TaskInstance>()
                .Where(t => t.EntityId == entityId
                         && t.WorkflowStepId.HasValue
                         && stepIds.Contains(t.WorkflowStepId.Value)
                         && OpenStatuses.Contains(t.Status))
                .Select(t => t.WorkflowStepId!.Value)
                .ToListAsync())
            .ToHashSet();

        var newInstances = new List<TaskInstance>();
        var auditEntries = new List<TaskAuditEntry>();

        foreach (var step in steps)
        {
            if (alreadyOpen.Contains(step.Id))
            {
                _logger.LogDebug(
                    "WorkflowEngine: step {StepId} already has an open task on {EntityId} — skipping.",
                    step.Id, entityId);
                continue;
            }

            if (!EvaluateCondition(step.TriggerCondition, context, out var conditionError))
            {
                if (conditionError != null)
                    _logger.LogWarning(
                        "WorkflowEngine: step {StepId} condition '{Condition}' is invalid ({Error}) — step skipped.",
                        step.Id, step.TriggerCondition, conditionError);
                else
                    _logger.LogDebug(
                        "WorkflowEngine: step {StepId} condition '{Condition}' not met — skipping.",
                        step.Id, step.TriggerCondition);
                continue;
            }

            var visibleFrom = await ResolveVisibleFromAsync(step.TaskType.VisibleFromFormula, dateContext, now);

            newInstances.Add(new TaskInstance
            {
                TaskTypeId             = step.TaskTypeId,
                WorkflowStepId         = step.Id,
                EntityType             = entityType,
                EntityId               = entityId,
                AssignedUserId         = ResolveAssignedUser(step.TaskType.AssignedRoleTemplate, context),
                AssignedRoleExpression = step.TaskType.AssignedRoleTemplate,
                Status                 = TaskInstanceStatus.Open,
                Priority               = step.TaskType.DefaultPriority,
                DueDate                = await ResolveDueDateAsync(step.TaskType.DueDateFormula, dateContext, now),
                VisibleFrom            = visibleFrom,
                ReferenceUrl           = BuildReferenceUrl(entityType, entityId, context),
                CreatedAt              = now,
                UpdatedAt              = now,
            });
            auditEntries.Add(new TaskAuditEntry
            {
                Action    = TaskAuditAction.Created,
                Timestamp = now,
                Notes     = auditNote,
            });

            _logger.LogInformation(
                "WorkflowEngine: creating TaskInstance for step '{StepId}' (task type '{TaskType}', entity {EntityType} {EntityId}).",
                step.Id, step.TaskType.Name, entityType, entityId);
        }

        if (newInstances.Count == 0)
            return;

        Db.Set<TaskInstance>().AddRange(newInstances);
        await Db.SaveChangesAsync();

        for (var i = 0; i < newInstances.Count; i++)
            auditEntries[i].TaskInstanceId = newInstances[i].Id;

        Db.Set<TaskAuditEntry>().AddRange(auditEntries);
        await Db.SaveChangesAsync();
    }

    private void DetachPendingTaskInstances()
    {
        try
        {
            foreach (var entry in Db.ChangeTracker.Entries()
                         .Where(e => e.State == EntityState.Added && e.Entity is TaskInstance or TaskAuditEntry)
                         .ToList())
                entry.State = EntityState.Detached;
        }
        catch
        {
            // best effort — the original failure is already logged
        }
    }

    // ── Context ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the context the engine evaluates against: the record's current fields
    /// (see <see cref="WorkflowEventCatalog"/>), then the caller's values on top, then CreatedDate/Today.
    /// </summary>
    private async Task<Dictionary<string, object>> BuildFullContextAsync(
        TaskEntityType entityType, Guid entityId, Dictionary<string, object> callerContext, DateTime now)
    {
        var ctx = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        try
        {
            switch (entityType)
            {
                case TaskEntityType.Submission:
                    await AddSubmissionFieldsAsync(ctx, entityId, includeStatus: true);
                    break;
                case TaskEntityType.Quote:
                    await AddQuoteFieldsAsync(ctx, entityId);
                    break;
                case TaskEntityType.PolicyTransaction:
                    await AddPolicyTransactionFieldsAsync(ctx, entityId);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Enrichment is best effort; the caller's context still drives the engine.
            _logger.LogWarning(ex, "WorkflowEngine: could not load context for {EntityType} {EntityId}.", entityType, entityId);
        }

        foreach (var (key, value) in callerContext)
            ctx[key] = value;

        ctx["CreatedDate"] = now;
        ctx["Today"] = now;
        return ctx;
    }

    private async Task AddSubmissionFieldsAsync(Dictionary<string, object> ctx, Guid submissionId, bool includeStatus)
    {
        // FindAsync sees tracked (incl. not-yet-saved) entities first.
        var s = await Db.Set<Submission>().FindAsync(submissionId);
        if (s == null) return;

        if (includeStatus) ctx["Status"] = s.Status.ToString();
        ctx["SubmissionId"] = s.Id;
        ctx["UnderwriterId"] = s.UnderwriterId;
        if (s.AssistantUWId.HasValue) ctx["AssistantUWId"] = s.AssistantUWId.Value;
        if (s.AgentId.HasValue) ctx["AgentId"] = s.AgentId.Value;
        if (includeStatus)
        {
            if (s.EffectiveDate.HasValue) ctx["EffectiveDate"] = ToUtc(s.EffectiveDate.Value);
            if (s.ExpirationDate.HasValue) ctx["ExpirationDate"] = ToUtc(s.ExpirationDate.Value);
        }

        var insured = await Db.Set<Insured>().FindAsync(s.InsuredId);
        if (insured != null && !string.IsNullOrWhiteSpace(insured.State))
            ctx["State"] = insured.State;
    }

    private async Task AddQuoteFieldsAsync(Dictionary<string, object> ctx, Guid quoteId)
    {
        var q = await Db.Set<Quote>().FindAsync(quoteId);
        if (q == null) return;

        await AddSubmissionFieldsAsync(ctx, q.SubmissionId, includeStatus: false);
        ctx["QuoteId"] = q.Id;
        ctx["Status"] = q.Status.ToString();
        ctx["LineOfBusiness"] = q.LineOfBusiness.ToString();
        ctx["CarrierId"] = q.CarrierId;
        if (q.ProgramId.HasValue) ctx["ProgramId"] = q.ProgramId.Value;
        ctx["EffectiveDate"] = ToUtc(q.EffectiveDate);
        ctx["ExpirationDate"] = ToUtc(q.ExpirationDate);
        if (q.BoundDate.HasValue) ctx["BoundDate"] = ToUtc(q.BoundDate.Value);
    }

    private async Task AddPolicyTransactionFieldsAsync(Dictionary<string, object> ctx, Guid transactionId)
    {
        var t = await Db.Set<PolicyTransaction>().FindAsync(transactionId);
        if (t == null) return;

        var policy = await Db.Set<Policy>().FindAsync(t.PolicyId);
        if (policy != null)
        {
            await AddSubmissionFieldsAsync(ctx, policy.SubmissionId, includeStatus: false);
            ctx["LineOfBusiness"] = policy.LineOfBusiness.ToString();
            ctx["CarrierId"] = policy.CarrierId;
            if (policy.ProgramId.HasValue) ctx["ProgramId"] = policy.ProgramId.Value;
            ctx["PolicyEffectiveDate"] = ToUtc(policy.EffectiveDate);
            ctx["ExpirationDate"] = ToUtc(policy.ExpirationDate);
        }

        ctx["PolicyTransactionId"] = t.Id;
        ctx["PolicyId"] = t.PolicyId;
        ctx["PolicyTransactionNumber"] = t.TransactionNumber;
        ctx["TransactionType"] = t.TransactionType.ToString();
        ctx["PolicyTransactionType"] = t.TransactionType.ToString();
        ctx["Status"] = t.Status.ToString();
        ctx["PolicyTransactionStatus"] = t.Status.ToString();
        ctx["EffectiveDate"] = ToUtc(t.EffectiveDate);
    }

    private static DateTime ToUtc(DateOnly d) => d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    private static string? BuildReferenceUrl(TaskEntityType entityType, Guid entityId, Dictionary<string, object> context) =>
        entityType switch
        {
            TaskEntityType.Submission => $"/submissions/{entityId}",
            TaskEntityType.Quote => $"/quotes/{entityId}",
            TaskEntityType.Policy => $"/policies/{entityId}",
            TaskEntityType.ComplianceDocument => $"/compliance-documentation/{entityId}",
            TaskEntityType.Account => $"/insureds/{entityId}",
            TaskEntityType.PolicyTransaction when context.TryGetValue("PolicyId", out var p) && p is Guid policyId
                => $"/policies/{policyId}",
            _ => null,
        };

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Extracts DateTime-typed values from the context bag for the formula engine.
    /// DateOnly values are converted to DateTime (midnight UTC).
    /// </summary>
    private static Dictionary<string, DateTime> BuildDateContext(Dictionary<string, object> context)
    {
        var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in context)
        {
            switch (value)
            {
                case DateTime dt:
                    result[key] = dt;
                    break;
                case DateOnly d:
                    result[key] = d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                    break;
            }
        }
        return result;
    }

    /// <summary>
    /// Resolves the assigned user from the context bag using the task type's assignee expression:
    /// a context key ("UnderwriterId", "AssistantUWId"), a friendly name for one ("Underwriter",
    /// "AssistantUW"), or a literal user Guid. Anything else (e.g. a role with no person on the
    /// record) leaves the task unassigned.
    /// </summary>
    public static Guid? ResolveAssignedUser(string? expression, Dictionary<string, object> context)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return null;

        var key = expression.Trim();
        var candidates = new List<string> { key };
        if (AssigneeAliases.TryGetValue(key, out var alias)) candidates.Add(alias);
        candidates.Add(key + "Id");

        foreach (var candidate in candidates)
        {
            if (!context.TryGetValue(candidate, out var val)) continue;
            var resolved = val switch
            {
                Guid g   => g == Guid.Empty ? (Guid?)null : g,
                string s => Guid.TryParse(s, out var parsed) ? parsed : null,
                _        => null
            };
            if (resolved.HasValue) return resolved;
        }

        // Fallback: expression might itself be a literal Guid
        return Guid.TryParse(key, out var literal) ? literal : null;
    }

    /// <summary>
    /// Evaluates a TriggerCondition against the context. Supported:
    /// <c>Key=Value</c>, <c>Key!=Value</c>, and several joined with <c>&amp;&amp;</c> (all must hold).
    /// Values may list alternatives with <c>|</c> (e.g. <c>TransactionType=Endorsement|Cancellation</c>).
    /// A null/empty condition is always true. A malformed condition is false (fails closed) and
    /// <paramref name="error"/> says why.
    /// </summary>
    public static bool EvaluateCondition(string? condition, Dictionary<string, object> context, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(condition))
            return true;

        foreach (var rawClause in condition.Split("&&"))
        {
            var clause = rawClause.Trim();
            var notEquals = clause.Contains("!=");
            var parts = notEquals ? clause.Split("!=", 2) : clause.Split('=', 2);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
            {
                error = $"'{clause}' is not Field=Value or Field!=Value";
                return false;
            }

            var key = parts[0].Trim();
            var allowed = parts[1].Split('|').Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
            var actual = context.TryGetValue(key, out var ctxVal) ? ctxVal?.ToString() : null;
            var matches = actual != null && allowed.Any(v => string.Equals(actual, v, StringComparison.OrdinalIgnoreCase));

            if (notEquals ? matches : !matches)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Evaluates the DueDateFormula via IDueDateFormulaService.
    /// Falls back to now + 7 calendar days if the formula is absent or fails.
    /// </summary>
    private async Task<DateTime> ResolveDueDateAsync(
        string? formula,
        Dictionary<string, DateTime> dateContext,
        DateTime fallbackBase)
    {
        if (string.IsNullOrWhiteSpace(formula))
            return fallbackBase.AddDays(7);

        var result = await _formulaService.EvaluateAsync(formula, dateContext);
        if (!result.IsSuccess)
        {
            _logger.LogWarning(
                "WorkflowEngine: formula '{Formula}' failed ({Code}: {Msg}) — using +7d fallback.",
                formula, result.ErrorCode, result.ErrorMessage);
            return fallbackBase.AddDays(7);
        }

        return result.Value;
    }

    /// <summary>
    /// Evaluates the task type's show-from formula. Null (visible now) when blank, already
    /// in the past, or the formula can't be evaluated.
    /// </summary>
    private async Task<DateTime?> ResolveVisibleFromAsync(
        string? formula,
        Dictionary<string, DateTime> dateContext,
        DateTime now)
    {
        if (string.IsNullOrWhiteSpace(formula))
            return null;

        var result = await _formulaService.EvaluateAsync(formula, dateContext);
        if (!result.IsSuccess)
        {
            _logger.LogWarning(
                "WorkflowEngine: show-from formula '{Formula}' failed ({Code}: {Msg}) — task visible now.",
                formula, result.ErrorCode, result.ErrorMessage);
            return null;
        }

        return result.Value > now ? result.Value : null;
    }
}
