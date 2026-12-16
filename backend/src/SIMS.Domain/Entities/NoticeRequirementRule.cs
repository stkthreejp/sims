using SIMS.Domain.Enums;

namespace SIMS.Domain.Entities;

public enum NoticeRuleType
{
    Cancellation = 1,
    NonRenewal = 2,
}

public enum NoticeRuleReasonScope
{
    Any = 0,
    NonPayment = 1,
    OtherThanNonPayment = 2,
}

/// <summary>
/// The statutory minimum notice for a state (WS13), keyed in from the cancellation law chart.
/// A cancellation or non-renewal notice is refused when its notice or mailing days are below the
/// matching rule, and when no rule matches the insured's state at all (fail closed).
/// </summary>
public class NoticeRequirementRule : BaseEntity
{
    public string StateCode { get; set; } = string.Empty;     // 2-letter state code
    public NoticeRuleType NoticeType { get; set; } = NoticeRuleType.Cancellation;
    public NoticeRuleReasonScope ReasonScope { get; set; } = NoticeRuleReasonScope.Any;
    public PolicyLineOfBusiness? LineOfBusiness { get; set; } // null = every line

    public int MinimumNoticeDays { get; set; }
    public int MinimumMailingDays { get; set; }

    public string? Citation { get; set; }
    public string? Notes { get; set; }

    public DateOnly EffectiveDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public bool IsActive { get; set; } = true;
}
