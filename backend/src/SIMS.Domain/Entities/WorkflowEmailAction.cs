using SIMS.Domain.Enums;

namespace SIMS.Domain.Entities;

/// <summary>
/// An email a workflow template sends when its trigger event fires: a Doc Library email template,
/// who it goes to, which documents to attach, whether a person reviews it first, and when to send
/// (straight away, or on a date formula such as <c>ExpirationDate-90d</c>).
/// </summary>
public class WorkflowEmailAction : BaseEntity
{
    public Guid WorkflowTemplateId { get; set; }
    public WorkflowTemplate WorkflowTemplate { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    public int StepOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string? TriggerCondition { get; set; }

    /// <summary>Doc Library template (Kind Email or DocumentAndEmail) for the subject and body.</summary>
    public Guid EmailTemplateId { get; set; }
    public DocumentTemplate EmailTemplate { get; set; } = null!;
    public OutboundCommunicationPurpose Purpose { get; set; } = OutboundCommunicationPurpose.Other;

    /// <summary>Recipients, separated by commas or semicolons: <c>Agent</c>, <c>Underwriter</c>,
    /// <c>AssistantUW</c>, <c>Insured</c>, or a literal email address.</summary>
    public string ToRecipients { get; set; } = "Agent";
    public string? CcRecipients { get; set; }
    /// <summary>Reply-to: a recipient token or an address. Blank = the underwriter on record.</summary>
    public string? ReplyTo { get; set; }

    /// <summary>Doc Library document templates generated as PDFs and attached (e.g. binder, invoice).</summary>
    public List<Guid> AttachmentTemplateIds { get; set; } = new();
    /// <summary>Existing documents attached by type (the newest of each), e.g. <c>Binder</c>, <c>IssuedPolicyPacket</c>.</summary>
    public List<string> AttachExistingDocumentTypes { get; set; } = new();

    public WorkflowEmailSendMode SendMode { get; set; } = WorkflowEmailSendMode.Draft;
    /// <summary>Blank = send as soon as the event fires. Otherwise a date formula (Field±Nd/bd).</summary>
    public string? SendDateFormula { get; set; }
    /// <summary>When due, skip the email unless the policy is still Active (not cancelled, non-renewed, expired or renewed).</summary>
    public bool OnlyIfPolicyActive { get; set; } = true;

    public Guid? CreatedById { get; set; }
}
