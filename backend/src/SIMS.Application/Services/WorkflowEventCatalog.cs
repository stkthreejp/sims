using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>A field the workflow engine puts in an event's context. Date fields can anchor
/// due-date / show-from formulas; any field can be used in a step's trigger condition.</summary>
public record WorkflowEventField(string Name, string Kind, string Description);

public record WorkflowEventDefinition(string EventName, TaskEntityType EntityType, string Description);

/// <summary>
/// Code-side source of truth for the events the application fires through
/// <see cref="SIMS.Application.Interfaces.Services.IWorkflowEngineService"/>. The startup seeder
/// upserts these into <c>system_events</c> so admins can attach workflow templates to them.
/// Adding a new FireEventAsync call? Add its event name here too.
/// </summary>
public static class WorkflowEventCatalog
{
    public const string KindDate = "date";
    public const string KindText = "text";
    public const string KindId = "id";
    public const string KindNumber = "number";

    public static readonly IReadOnlyList<WorkflowEventField> CommonFields =
    [
        new("CreatedDate", KindDate, "When the event fired (the task's creation time)."),
        new("Today", KindDate, "Same as CreatedDate."),
    ];

    public static readonly IReadOnlyDictionary<TaskEntityType, IReadOnlyList<WorkflowEventField>> EntityFields =
        new Dictionary<TaskEntityType, IReadOnlyList<WorkflowEventField>>
        {
            [TaskEntityType.Submission] =
            [
                new("Status", KindText, "Submission status (New, InProgress, Quoted, Bound, Declined, Withdrawn)."),
                new("EffectiveDate", KindDate, "Submission effective date."),
                new("ExpirationDate", KindDate, "Submission expiration date."),
                new("State", KindText, "Insured's state (2-letter)."),
                new("UnderwriterId", KindId, "Underwriter on the submission."),
                new("AssistantUWId", KindId, "Assistant underwriter on the submission."),
                new("AgentId", KindId, "Agent on the submission."),
            ],
            [TaskEntityType.Quote] =
            [
                new("Status", KindText, "Quote status (Draft, Submitted, Quoted, Bound, Declined, Expired, Cancelled)."),
                new("LineOfBusiness", KindText, "Quote line of business (GeneralLiability, InlandMarine, AutoLiability, AutoPhysicalDamage)."),
                new("State", KindText, "Insured's state (2-letter)."),
                new("EffectiveDate", KindDate, "Quote effective date."),
                new("ExpirationDate", KindDate, "Quote expiration date."),
                new("BoundDate", KindDate, "Bind date (bound quotes only)."),
                new("ProgramId", KindId, "Program on the quote."),
                new("CarrierId", KindId, "Carrier on the quote."),
                new("SubmissionId", KindId, "Parent submission."),
                new("UnderwriterId", KindId, "Underwriter on the submission."),
                new("AssistantUWId", KindId, "Assistant underwriter on the submission."),
                new("AgentId", KindId, "Agent on the submission."),
            ],
            [TaskEntityType.PolicyTransaction] =
            [
                new("TransactionType", KindText, "NewBusiness, Endorsement, Renewal, Cancellation, Reinstatement, Audit, NonRenewal or Rewrite."),
                new("Status", KindText, "Transaction status after the event (e.g. Submitted, Issued, Completed)."),
                new("FromStatus", KindText, "Transaction status before the event (status-change events only)."),
                new("PolicyTransactionNumber", KindText, "Transaction number."),
                new("LineOfBusiness", KindText, "Policy line of business (GeneralLiability, InlandMarine, AutoLiability, AutoPhysicalDamage)."),
                new("State", KindText, "Insured's state (2-letter)."),
                new("EffectiveDate", KindDate, "Transaction effective date."),
                new("PolicyEffectiveDate", KindDate, "Policy term effective date."),
                new("ExpirationDate", KindDate, "Policy term expiration date."),
                new("PolicyId", KindId, "The policy."),
                new("ProgramId", KindId, "Program on the policy."),
                new("CarrierId", KindId, "Carrier on the policy."),
                new("UnderwriterId", KindId, "Underwriter on the submission."),
                new("AssistantUWId", KindId, "Assistant underwriter on the submission."),
                new("AgentId", KindId, "Agent on the submission."),
            ],
        };

    /// <summary>Extra fields that only the billing events add on top of the PolicyTransaction fields.</summary>
    public static readonly IReadOnlyList<WorkflowEventField> BillingFields =
    [
        new("InvoiceNumber", KindText, "Invoice number."),
        new("InvoiceDate", KindDate, "Invoice date."),
        new("InvoiceTotal", KindNumber, "Invoice total (premium + fees)."),
        new("InvoiceStatus", KindText, "Invoice status after the event (Posted, PartiallyPaid, Paid)."),
    ];

    public static readonly IReadOnlyList<WorkflowEventField> PaymentFields =
    [
        new("ReceiptNumber", KindText, "Receipt number."),
        new("ReceivedDate", KindDate, "Date the payment was received."),
        new("AmountApplied", KindNumber, "Gross amount applied to the invoice."),
    ];

    public const string SubjectivitiesOpen = "policy.subjectivities.open";

    /// <summary>Extra fields on the open-subjectivities event (WS13a).</summary>
    public static readonly IReadOnlyList<WorkflowEventField> SubjectivityFields =
    [
        new("OpenSubjectivityCount", KindNumber, "How many subjectivities were still open at bind."),
        new("SubjectivitiesDueDate", KindDate, "Earliest due date of the open subjectivities (use e.g. SubjectivitiesDueDate-7d for a reminder)."),
    ];

    private const string InvoiceCreated = "invoice.created";
    private const string CashApplied = "payment.cash.applied";
    private const string InvoicePaid = "invoice.paid";

    public static readonly IReadOnlyList<WorkflowEventDefinition> Events = BuildEvents();

    private static List<WorkflowEventDefinition> BuildEvents()
    {
        var list = new List<WorkflowEventDefinition>
        {
            new("submission.created", TaskEntityType.Submission, "A submission was created."),
            new("submission.status.inprogress", TaskEntityType.Submission, "Submission moved to In Progress."),
            new("submission.status.quoted", TaskEntityType.Submission, "Submission moved to Quoted."),
            new("submission.status.bound", TaskEntityType.Submission, "Submission moved to Bound."),
            new("submission.status.declined", TaskEntityType.Submission, "Submission was declined."),
            new("submission.status.withdrawn", TaskEntityType.Submission, "Submission was withdrawn."),

            new("quote.created", TaskEntityType.Quote, "A quote was created (including renewal and rewrite quotes)."),
            new("quote.status.submitted", TaskEntityType.Quote, "Quote moved to Submitted."),
            new("quote.status.quoted", TaskEntityType.Quote, "Quote moved to Quoted."),
            new("quote.status.declined", TaskEntityType.Quote, "Quote was declined."),
            new("quote.status.cancelled", TaskEntityType.Quote, "Quote was cancelled."),
            new("quote.status.expired", TaskEntityType.Quote, "Quote expired."),
            new("quote.status.bound", TaskEntityType.Quote, "Quote was bound (policy, new-business transaction and invoice now exist)."),

            new("policy.transaction.created", TaskEntityType.PolicyTransaction,
                "Any policy transaction was created. Filter with a condition such as TransactionType=Endorsement."),
        };

        foreach (var (status, label) in new[]
        {
            ("submitted", "Submitted"), ("in_review", "In Review"), ("referred", "Referred"),
            ("approved", "Approved"), ("quoted", "Quoted"), ("accepted", "Accepted"), ("bound", "Bound"),
            ("notice_pending", "Notice Pending"), ("notice_sent", "Notice Sent"),
            ("pending_effective_date", "Pending Effective Date"), ("issued", "Issued"),
            ("completed", "Completed"), ("declined", "Declined"), ("withdrawn", "Withdrawn"), ("voided", "Voided"),
        })
        {
            list.Add(new($"policy.transaction.{status}", TaskEntityType.PolicyTransaction,
                $"A policy transaction (any type) moved to {label}. Filter with a condition such as TransactionType=Cancellation."));
        }

        list.Add(new(InvoiceCreated, TaskEntityType.PolicyTransaction, "An invoice was created for a policy transaction (bind, endorsement, etc.)."));
        list.Add(new(CashApplied, TaskEntityType.PolicyTransaction, "A payment (receipt) was applied to a policy transaction's invoice, in full or in part."));
        list.Add(new(InvoicePaid, TaskEntityType.PolicyTransaction, "A policy transaction's invoice became fully paid."));
        list.Add(new(SubjectivitiesOpen, TaskEntityType.PolicyTransaction,
            "A policy was bound with subjectivities still open. Emails queued from this event are skipped once every subjectivity is cleared."));
        return list;
    }

    public static WorkflowEventDefinition? Find(string eventName) =>
        Events.FirstOrDefault(e => string.Equals(e.EventName, eventName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every field available to templates on this event (common + entity + event-specific).</summary>
    public static IReadOnlyList<WorkflowEventField> FieldsFor(string eventName)
    {
        var def = Find(eventName);
        if (def == null) return CommonFields;

        var fields = new List<WorkflowEventField>(CommonFields);
        if (EntityFields.TryGetValue(def.EntityType, out var entityFields))
            fields.AddRange(entityFields);
        if (def.EventName is InvoiceCreated or CashApplied or InvoicePaid)
            fields.AddRange(BillingFields);
        if (def.EventName is CashApplied or InvoicePaid)
            fields.AddRange(PaymentFields);
        if (def.EventName is SubjectivitiesOpen)
            fields.AddRange(SubjectivityFields);
        return fields;
    }

    /// <summary>All date field names usable in a formula on any event (for formula validation).</summary>
    public static IReadOnlySet<string> AllDateFieldNames { get; } =
        CommonFields
            .Concat(EntityFields.Values.SelectMany(f => f))
            .Concat(BillingFields)
            .Concat(PaymentFields)
            .Concat(SubjectivityFields)
            .Where(f => f.Kind == KindDate)
            .Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
