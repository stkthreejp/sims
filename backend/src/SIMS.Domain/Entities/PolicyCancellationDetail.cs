namespace SIMS.Domain.Entities;

public class PolicyCancellationDetail : BaseEntity
{
    public Guid PolicyTransactionId { get; set; }
    public string ReasonCode { get; set; } = string.Empty;
    public string ReasonLabel { get; set; } = string.Empty;
    public string ReasonCategory { get; set; } = string.Empty;
    public string ReasonLanguageTemplate { get; set; } = string.Empty;
    public string ReasonInputsJson { get; set; } = "{}";
    public string ResolvedReasonLanguage { get; set; } = string.Empty;
    public DateOnly NoticeMailingDate { get; set; }
    public int NoticeRequirementDays { get; set; }
    public int MailingDays { get; set; }
    public DateOnly CancellationEffectiveDate { get; set; }
    public string Method { get; set; } = string.Empty;
    public Guid? NoticeTemplateId { get; set; }
    public string? LegalRequirementSnapshotJson { get; set; }
    public string? ComplianceChecklistSnapshotJson { get; set; }

    // Statutory minimum applied when the notice was issued (WS13): the rule's notice + mailing days.
    public Guid? NoticeRuleId { get; set; }
    public int? StatutoryMinimumNoticeDays { get; set; }
    public int? StatutoryMinimumMailingDays { get; set; }
    public string? StatutoryCitation { get; set; }

    // Proof of mailing (WS13). Completing the cancellation requires it.
    public DateOnly? MailedDate { get; set; }
    public string? ProofOfMailingMethod { get; set; }      // e.g. "Certified Mail", "Certificate of Mailing", "Email"
    public string? ProofOfMailingReference { get; set; }   // tracking / certificate number
    public Guid? ProofOfMailingAttachmentId { get; set; }
    public DateTime? ProofOfMailingRecordedAt { get; set; }
    public Guid? ProofOfMailingRecordedById { get; set; }

    // Copies of the notice generated for additional interests (loss payees, additional insureds).
    public int AdditionalInterestCopyCount { get; set; }

    public PolicyTransaction PolicyTransaction { get; set; } = null!;
    public DocumentTemplate? NoticeTemplate { get; set; }
}
