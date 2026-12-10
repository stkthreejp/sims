namespace SIMS.Domain.Enums;

/// <summary>What the automation does once a workflow email is due.</summary>
public enum WorkflowEmailSendMode
{
    /// <summary>Build the email (with attachments) as a draft on the record for someone to review and send.</summary>
    Draft = 0,
    /// <summary>Build and send the email without review.</summary>
    Automatic = 1,
}

public enum AutomatedEmailStatus
{
    /// <summary>Waiting for its send date.</summary>
    Pending = 0,
    /// <summary>Claimed by the background job and being built right now.</summary>
    Processing = 1,
    /// <summary>Built as a draft on the record, waiting for review.</summary>
    DraftCreated = 2,
    Sent = 3,
    /// <summary>Not sent on purpose (policy cancelled / non-renewed, send date already passed, rule turned off).</summary>
    Skipped = 4,
    Failed = 5,
    /// <summary>Cancelled by a person before it was sent.</summary>
    Cancelled = 6,
}
