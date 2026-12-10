using SIMS.Domain.Enums;

namespace SIMS.Application.DTOs.Tasks;

// ── WorkflowTemplate ─────────────────────────────────────────────────────────

public class WorkflowTemplateListItemDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public Guid TriggerEventId { get; set; }
    public string TriggerEventName { get; set; } = string.Empty;
    public TaskEntityType EntityType { get; set; }
    public int StepCount { get; set; }
    public int EmailActionCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class WorkflowTemplateDto : WorkflowTemplateListItemDto
{
    public List<WorkflowStepDto> Steps { get; set; } = [];
    public List<WorkflowEmailActionDto> EmailActions { get; set; } = [];
}

public class WorkflowTemplateCreateDto
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid TriggerEventId { get; set; }
    public TaskEntityType EntityType { get; set; }
}

public class WorkflowTemplateUpdateDto : WorkflowTemplateCreateDto { }

public class WorkflowStepDto
{
    public Guid Id { get; set; }
    public int StepOrder { get; set; }
    public Guid TaskTypeId { get; set; }
    public string TaskTypeName { get; set; } = string.Empty;
    public Guid? DependsOnStepId { get; set; }
    public string? TriggerCondition { get; set; }
}

public class WorkflowStepUpsertDto
{
    public Guid? Id { get; set; }
    public int StepOrder { get; set; }
    public Guid TaskTypeId { get; set; }
    public Guid? DependsOnStepId { get; set; }
    public string? TriggerCondition { get; set; }
}

// ── Workflow email actions ───────────────────────────────────────────────────

public class WorkflowEmailActionUpsertDto
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int StepOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public string? TriggerCondition { get; set; }
    public Guid EmailTemplateId { get; set; }
    public OutboundCommunicationPurpose Purpose { get; set; } = OutboundCommunicationPurpose.Other;
    public string ToRecipients { get; set; } = "Agent";
    public string? CcRecipients { get; set; }
    public string? ReplyTo { get; set; }
    public List<Guid> AttachmentTemplateIds { get; set; } = [];
    public List<string> AttachExistingDocumentTypes { get; set; } = [];
    public WorkflowEmailSendMode SendMode { get; set; } = WorkflowEmailSendMode.Draft;
    public string? SendDateFormula { get; set; }
    public bool OnlyIfPolicyActive { get; set; } = true;
}

public class WorkflowEmailActionDto : WorkflowEmailActionUpsertDto
{
    public string EmailTemplateName { get; set; } = string.Empty;
}

public class AutomatedEmailDto
{
    public Guid Id { get; set; }
    public Guid WorkflowEmailActionId { get; set; }
    public string ActionName { get; set; } = string.Empty;
    public string WorkflowTemplateName { get; set; } = string.Empty;
    public WorkflowEmailSendMode SendMode { get; set; }
    public string EventName { get; set; } = string.Empty;
    public TaskEntityType EntityType { get; set; }
    public Guid EntityId { get; set; }
    public Guid? PolicyId { get; set; }
    public string? PolicyNumber { get; set; }
    public Guid? PolicyTransactionId { get; set; }
    public DateTime DueAt { get; set; }
    public AutomatedEmailStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public string? Note { get; set; }
    public Guid? OutboundCommunicationId { get; set; }
    public OutboundCommunicationStatus? CommunicationStatus { get; set; }
    public string? Subject { get; set; }
    public string? ToAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}

// ── SystemEvent ──────────────────────────────────────────────────────────────

public class SystemEventDto
{
    public Guid Id { get; set; }
    public string EventName { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>The record type the event fires on (templates must use the same entity type). Null for events not in the code catalog.</summary>
    public TaskEntityType? EntityType { get; set; }
    /// <summary>Fields available to formulas and trigger conditions on this event.</summary>
    public List<SystemEventFieldDto> Fields { get; set; } = [];
}

public class SystemEventFieldDto
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

// ── HolidayCalendar ──────────────────────────────────────────────────────────

public class HolidayCalendarDto
{
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class HolidayCalendarCreateDto
{
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
}

// ── EscalationRule ───────────────────────────────────────────────────────────

public class EscalationRuleDto
{
    public Guid Id { get; set; }
    public Guid? TaskTypeId { get; set; }
    public string? TaskTypeName { get; set; }
    public int HoursOverdue { get; set; }
    public string NotifyRoleName { get; set; } = string.Empty;
    public bool IncreasePriority { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class EscalationRuleCreateDto
{
    public Guid? TaskTypeId { get; set; }
    public int HoursOverdue { get; set; }
    public string NotifyRoleName { get; set; } = string.Empty;
    public bool IncreasePriority { get; set; }
    public bool IsActive { get; set; } = true;
}

public class EscalationRuleUpdateDto : EscalationRuleCreateDto { }
