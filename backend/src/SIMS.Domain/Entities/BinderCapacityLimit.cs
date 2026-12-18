using SIMS.Domain.Enums;

namespace SIMS.Domain.Entities;

/// <summary>
/// Binding-authority capacity (WS15): the premium a coverholder may write under one
/// program/carrier/line-of-business binder section during a binder period, optionally
/// narrowed to one state. Written premium is accumulated from posted invoices (net of
/// return premium) on policies whose effective date falls in the period.
/// Figures live in config only; nothing about a specific binder is hard-coded.
/// </summary>
public class BinderCapacityLimit : BaseEntity
{
    public Guid ProgramCarrierLineOfBusinessId { get; set; }

    /// <summary>Two-letter state for a per-state cap; null = the whole section aggregate.</summary>
    public string? StateCode { get; set; }

    /// <summary>Binder reference shown on reports (e.g. the UMR or section name).</summary>
    public string? BinderReference { get; set; }

    /// <summary>Binder period: policies incepting in [PeriodStart, PeriodEnd] count against this limit.</summary>
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }

    /// <summary>Premium income limit for the period, in the carrier's currency.</summary>
    public decimal PremiumLimit { get; set; }

    public BinderCapacityPremiumBasis PremiumBasis { get; set; } = BinderCapacityPremiumBasis.Gross;

    /// <summary>Utilization at which binds show a capacity warning (percent of the limit).</summary>
    public decimal WarnAtPercent { get; set; } = 85m;

    /// <summary>Utilization at which binds are referred to the authority approval queue (percent of the limit).</summary>
    public decimal BlockAtPercent { get; set; } = 100m;

    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public ProgramCarrierLineOfBusiness ProgramCarrierLineOfBusiness { get; set; } = null!;
}
