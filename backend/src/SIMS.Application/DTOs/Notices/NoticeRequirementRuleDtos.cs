using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.DTOs.Notices;

public record NoticeRequirementRuleDto(
    Guid Id,
    string StateCode,
    NoticeRuleType NoticeType,
    NoticeRuleReasonScope ReasonScope,
    PolicyLineOfBusiness? LineOfBusiness,
    int MinimumNoticeDays,
    int MinimumMailingDays,
    string? Citation,
    string? Notes,
    DateOnly EffectiveDate,
    DateOnly? ExpirationDate,
    bool IsActive);

public record UpsertNoticeRequirementRuleRequest(
    string StateCode,
    NoticeRuleType NoticeType,
    NoticeRuleReasonScope ReasonScope,
    PolicyLineOfBusiness? LineOfBusiness,
    int MinimumNoticeDays,
    int MinimumMailingDays,
    string? Citation,
    string? Notes,
    DateOnly EffectiveDate,
    DateOnly? ExpirationDate,
    bool IsActive = true);

/// <summary>What the cancellation / non-renewal dialogs show before a notice is issued.</summary>
public record NoticeRequirementPreviewDto(
    bool RuleFound,
    Guid? RuleId,
    int? MinimumNoticeDays,
    int? MinimumMailingDays,
    string? Citation,
    string Message);
