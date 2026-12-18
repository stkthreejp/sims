using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Notices;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Policies;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class NoticeRequirementRuleService : INoticeRequirementRuleService
{
    private readonly DbContext _db;

    public NoticeRequirementRuleService(DbContext db) => _db = db;

    public async Task<IReadOnlyList<NoticeRequirementRuleDto>> GetAllAsync(bool includeInactive, CancellationToken ct = default)
    {
        var query = _db.Set<NoticeRequirementRule>().AsQueryable();
        if (!includeInactive)
            query = query.Where(r => r.IsActive);
        var rows = await query.ToListAsync(ct);
        return rows
            .OrderBy(r => r.StateCode)
            .ThenBy(r => r.NoticeType)
            .ThenBy(r => r.ReasonScope)
            .ThenBy(r => r.LineOfBusiness?.ToString())
            .ThenByDescending(r => r.EffectiveDate)
            .Select(Map)
            .ToList();
    }

    public async Task<Result<NoticeRequirementRuleDto>> CreateAsync(UpsertNoticeRequirementRuleRequest req, CancellationToken ct = default)
    {
        var error = Validate(req);
        if (error is not null)
            return Result<NoticeRequirementRuleDto>.Failure(error.Value.Code, error.Value.Message);

        var rule = new NoticeRequirementRule();
        Apply(rule, req);
        _db.Set<NoticeRequirementRule>().Add(rule);
        await _db.SaveChangesAsync(ct);
        return Result<NoticeRequirementRuleDto>.Success(Map(rule));
    }

    public async Task<Result<NoticeRequirementRuleDto>> UpdateAsync(Guid id, UpsertNoticeRequirementRuleRequest req, CancellationToken ct = default)
    {
        var error = Validate(req);
        if (error is not null)
            return Result<NoticeRequirementRuleDto>.Failure(error.Value.Code, error.Value.Message);

        var rule = await _db.Set<NoticeRequirementRule>().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
            return Result<NoticeRequirementRuleDto>.Failure("NOT_FOUND", "Notice rule not found.");

        Apply(rule, req);
        rule.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result<NoticeRequirementRuleDto>.Success(Map(rule));
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _db.Set<NoticeRequirementRule>().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
            return Result.Failure("NOT_FOUND", "Notice rule not found.");
        rule.IsDeleted = true;
        rule.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<NoticeRequirementPreviewDto> PreviewAsync(
        string? stateCode,
        NoticeRuleType noticeType,
        PolicyLineOfBusiness lineOfBusiness,
        string? reasonCode,
        DateOnly asOf,
        CancellationToken ct = default)
    {
        var state = NoticeRequirementRuleResolver.ToStateCode(stateCode);
        var candidates = await _db.Set<NoticeRequirementRule>()
            .Where(r => r.IsActive && r.StateCode == state && r.NoticeType == noticeType)
            .ToListAsync(ct);
        var rule = NoticeRequirementRuleResolver.Resolve(
            candidates, state, noticeType, lineOfBusiness,
            NoticeRequirementRuleResolver.IsNonPaymentReason(reasonCode), asOf);

        if (rule is null)
            return new NoticeRequirementPreviewDto(false, null, null, null, null,
                MissingRuleMessage(state, noticeType));

        return new NoticeRequirementPreviewDto(true, rule.Id, rule.MinimumNoticeDays, rule.MinimumMailingDays, rule.Citation,
            $"{state} requires at least {rule.MinimumNoticeDays} notice days plus {rule.MinimumMailingDays} mailing days.");
    }

    public static string MissingRuleMessage(string state, NoticeRuleType noticeType) =>
        $"No {(noticeType == NoticeRuleType.NonRenewal ? "non-renewal" : "cancellation")} notice rule is set up for {(string.IsNullOrWhiteSpace(state) ? "the insured's state" : state)}. Add the statutory minimum in Admin > Licensing & Legal > Notice Rules before issuing the notice.";

    private static (string Code, string Message)? Validate(UpsertNoticeRequirementRuleRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.StateCode) || req.StateCode.Trim().Length != 2)
            return ("INVALID_STATE", "State must be a 2-letter code.");
        if (!Enum.IsDefined(req.NoticeType))
            return ("INVALID_NOTICE_TYPE", "Notice type must be Cancellation or NonRenewal.");
        if (!Enum.IsDefined(req.ReasonScope))
            return ("INVALID_REASON_SCOPE", "Reason scope must be Any, NonPayment or OtherThanNonPayment.");
        if (req.MinimumNoticeDays < 0 || req.MinimumNoticeDays > 365)
            return ("INVALID_NOTICE_DAYS", "Minimum notice days must be between 0 and 365.");
        if (req.MinimumMailingDays < 0 || req.MinimumMailingDays > 60)
            return ("INVALID_MAILING_DAYS", "Minimum mailing days must be between 0 and 60.");
        if (req.ExpirationDate.HasValue && req.ExpirationDate < req.EffectiveDate)
            return ("INVALID_DATES", "Expiration date can't be before the effective date.");
        return null;
    }

    private static void Apply(NoticeRequirementRule rule, UpsertNoticeRequirementRuleRequest req)
    {
        rule.StateCode = req.StateCode.Trim().ToUpperInvariant();
        rule.NoticeType = req.NoticeType;
        rule.ReasonScope = req.ReasonScope;
        rule.LineOfBusiness = req.LineOfBusiness;
        rule.MinimumNoticeDays = req.MinimumNoticeDays;
        rule.MinimumMailingDays = req.MinimumMailingDays;
        rule.Citation = string.IsNullOrWhiteSpace(req.Citation) ? null : req.Citation.Trim();
        rule.Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        rule.EffectiveDate = req.EffectiveDate;
        rule.ExpirationDate = req.ExpirationDate;
        rule.IsActive = req.IsActive;
    }

    private static NoticeRequirementRuleDto Map(NoticeRequirementRule r) => new(
        r.Id, r.StateCode, r.NoticeType, r.ReasonScope, r.LineOfBusiness, r.MinimumNoticeDays, r.MinimumMailingDays,
        r.Citation, r.Notes, r.EffectiveDate, r.ExpirationDate, r.IsActive);
}
