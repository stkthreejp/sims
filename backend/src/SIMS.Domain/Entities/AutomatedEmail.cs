using SIMS.Domain.Enums;

namespace SIMS.Domain.Entities;

/// <summary>
/// One email queued by a <see cref="WorkflowEmailAction"/> for one record. The background job
/// builds it when <see cref="DueAt"/> passes and records what happened (draft, sent, skipped, failed).
/// </summary>
public class AutomatedEmail : BaseEntity
{
    public Guid WorkflowEmailActionId { get; set; }
    public WorkflowEmailAction WorkflowEmailAction { get; set; } = null!;

    public string EventName { get; set; } = string.Empty;
    public TaskEntityType EntityType { get; set; }
    public Guid EntityId { get; set; }

    public Guid? PolicyId { get; set; }
    public Guid? PolicyTransactionId { get; set; }
    public Guid? QuoteId { get; set; }
    public Guid? SubmissionId { get; set; }

    public DateTime DueAt { get; set; }
    public AutomatedEmailStatus Status { get; set; } = AutomatedEmailStatus.Pending;
    public int Attempts { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? Note { get; set; }

    public Guid? OutboundCommunicationId { get; set; }
    public OutboundCommunication? OutboundCommunication { get; set; }
}
