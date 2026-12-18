using SIMS.Domain.Enums;

namespace SIMS.Application.DTOs.BinderCapacity;

public record UpsertBinderCapacityLimitRequest(
    Guid ProgramCarrierLineOfBusinessId,
    string? StateCode,
    string? BinderReference,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal PremiumLimit,
    BinderCapacityPremiumBasis PremiumBasis,
    decimal WarnAtPercent,
    decimal BlockAtPercent,
    bool IsActive,
    string? Notes);

/// <summary>A capacity limit with its current utilization.</summary>
public record BinderCapacityUtilizationDto(
    Guid Id,
    Guid ProgramCarrierLineOfBusinessId,
    Guid ProgramId,
    string ProgramName,
    Guid CarrierId,
    string CarrierName,
    PolicyLineOfBusiness LineOfBusiness,
    string? StateCode,
    string? BinderReference,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal PremiumLimit,
    BinderCapacityPremiumBasis PremiumBasis,
    decimal WarnAtPercent,
    decimal BlockAtPercent,
    bool IsActive,
    string? Notes,
    decimal WrittenPremium,
    decimal RemainingPremium,
    decimal UtilizationPercent,
    int PolicyCount,
    BinderCapacityStatus Status);

/// <summary>One limit a quote would bind against, before and after the bind.</summary>
public record BinderCapacityQuoteImpactDto(
    BinderCapacityUtilizationDto Limit,
    decimal QuotePremium,
    decimal ProjectedWrittenPremium,
    decimal ProjectedUtilizationPercent,
    BinderCapacityStatus ProjectedStatus);

public record BinderCapacityQuoteCheckDto(
    Guid QuoteId,
    DateOnly EffectiveDate,
    BinderCapacityStatus OverallStatus,
    bool RequiresAuthorityApproval,
    string? Message,
    IReadOnlyList<BinderCapacityQuoteImpactDto> Limits);
