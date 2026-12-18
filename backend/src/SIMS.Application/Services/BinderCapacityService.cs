using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.BinderCapacity;
using SIMS.Application.DTOs.Underwriting;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>
/// Binding-authority capacity (WS15). Written premium is the sum of posted (non-voided) invoices on
/// policies under the limit's program/carrier/line (and state, for a per-state cap) whose effective
/// date falls in the binder period. Return-premium invoices are negative, so the total is net of returns.
/// </summary>
public class BinderCapacityService : IBinderCapacityService
{
    public const string BindActionCode = "quote.bind.binder-capacity";
    public const string BindApprovalType = "BinderCapacityOverLimit";

    private static readonly CultureInfo Usd = CultureInfo.GetCultureInfo("en-US");

    private readonly DbContext _db;
    private readonly IAuthorityApprovalService _authorityApproval;

    public BinderCapacityService(DbContext db, IAuthorityApprovalService authorityApproval)
    {
        _db = db;
        _authorityApproval = authorityApproval;
    }

    public async Task<IReadOnlyList<BinderCapacityUtilizationDto>> GetUtilizationAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var query = BaseQuery();
        if (!includeInactive)
            query = query.Where(l => l.IsActive);

        var limits = await query.ToListAsync(ct);
        var result = new List<BinderCapacityUtilizationDto>(limits.Count);
        foreach (var limit in limits)
            result.Add(await MapWithUtilizationAsync(limit, ct));

        return result
            .OrderBy(r => r.ProgramName)
            .ThenBy(r => r.CarrierName)
            .ThenBy(r => r.LineOfBusiness)
            .ThenBy(r => r.StateCode ?? string.Empty)
            .ThenByDescending(r => r.PeriodStart)
            .ToList();
    }

    public async Task<Result<BinderCapacityUtilizationDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        var limit = await BaseQuery().SingleOrDefaultAsync(l => l.Id == id, ct);
        return limit is null
            ? NotFound<BinderCapacityUtilizationDto>()
            : Result<BinderCapacityUtilizationDto>.Success(await MapWithUtilizationAsync(limit, ct));
    }

    public async Task<Result<BinderCapacityUtilizationDto>> CreateAsync(UpsertBinderCapacityLimitRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(null, request, ct);
        if (validation is not null)
            return Result<BinderCapacityUtilizationDto>.Failure(validation.Value.Code, validation.Value.Message);

        var limit = new BinderCapacityLimit();
        Apply(limit, request);
        _db.Set<BinderCapacityLimit>().Add(limit);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(limit.Id, ct);
    }

    public async Task<Result<BinderCapacityUtilizationDto>> UpdateAsync(Guid id, UpsertBinderCapacityLimitRequest request, CancellationToken ct = default)
    {
        var limit = await _db.Set<BinderCapacityLimit>().SingleOrDefaultAsync(l => l.Id == id, ct);
        if (limit is null)
            return NotFound<BinderCapacityUtilizationDto>();

        var validation = await ValidateAsync(id, request, ct);
        if (validation is not null)
            return Result<BinderCapacityUtilizationDto>.Failure(validation.Value.Code, validation.Value.Message);

        Apply(limit, request);
        limit.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(limit.Id, ct);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var limit = await _db.Set<BinderCapacityLimit>().SingleOrDefaultAsync(l => l.Id == id, ct);
        if (limit is null)
            return Result.Failure("BINDER_CAPACITY_LIMIT_NOT_FOUND", "Binder capacity limit was not found.");

        limit.IsDeleted = true;
        limit.DeletedAt = DateTime.UtcNow;
        limit.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<BinderCapacityQuoteCheckDto>> CheckQuoteAsync(Guid quoteId, DateOnly effectiveDate, CancellationToken ct = default)
    {
        var quote = await _db.Set<Quote>()
            .Include(q => q.Submission).ThenInclude(s => s.Insured)
            .SingleOrDefaultAsync(q => q.Id == quoteId && !q.IsDeleted, ct);
        if (quote is null)
            return Result<BinderCapacityQuoteCheckDto>.Failure("NOT_FOUND", "Quote not found.");

        var stateCode = NormalizeState(quote.Submission?.Insured?.State);
        var limits = quote.ProgramId is Guid programId
            ? await BaseQuery()
                .Where(l => l.IsActive
                    && l.ProgramCarrierLineOfBusiness.ProgramCarrier.ProgramConfigurationId == programId
                    && l.ProgramCarrierLineOfBusiness.ProgramCarrier.CarrierId == quote.CarrierId
                    && l.ProgramCarrierLineOfBusiness.LineOfBusiness == quote.LineOfBusiness
                    && l.PeriodStart <= effectiveDate
                    && l.PeriodEnd >= effectiveDate
                    && (l.StateCode == null || l.StateCode == stateCode))
                .ToListAsync(ct)
            : new List<BinderCapacityLimit>();

        var impacts = new List<BinderCapacityQuoteImpactDto>(limits.Count);
        foreach (var limit in limits.OrderBy(l => l.StateCode == null ? 0 : 1))
        {
            var current = await MapWithUtilizationAsync(limit, ct);
            var quotePremium = PremiumOnBasis(quote.PremiumAmount, quote.EffectiveCarrierRate, limit.PremiumBasis);
            var projected = current.WrittenPremium + quotePremium;
            var projectedPercent = Percent(projected, limit.PremiumLimit);
            impacts.Add(new BinderCapacityQuoteImpactDto(
                current,
                quotePremium,
                projected,
                projectedPercent,
                StatusFor(projected, limit)));
        }

        var overall = impacts.Count == 0
            ? BinderCapacityStatus.Ok
            : impacts.Max(i => i.ProjectedStatus);
        var requiresApproval = overall == BinderCapacityStatus.OverLimit;

        return Result<BinderCapacityQuoteCheckDto>.Success(new BinderCapacityQuoteCheckDto(
            quote.Id,
            effectiveDate,
            overall,
            requiresApproval,
            BuildMessage(impacts, overall),
            impacts));
    }

    public async Task<Result> EnsureBindCapacityAsync(
        Guid quoteId,
        DateOnly effectiveDate,
        IReadOnlyCollection<string> currentUserPermissions,
        Guid currentUserId,
        CancellationToken ct = default)
    {
        var check = await CheckQuoteAsync(quoteId, effectiveDate, ct);
        if (!check.IsSuccess)
            return Result.Success(); // the bind itself reports a missing quote

        var value = check.Value!;
        if (!value.RequiresAuthorityApproval)
            return Result.Success();

        var over = value.Limits.Where(l => l.ProjectedStatus == BinderCapacityStatus.OverLimit).ToList();
        var authority = await _authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Quote,
                quoteId,
                BindActionCode,
                "Bind over binder capacity",
                AppPermissions.UnderwritingAuthorityApprove,
                BindApprovalType,
                value.Message ?? "Binding this quote would exceed binder capacity.",
                JsonSerializer.Serialize(new
                {
                    QuoteId = quoteId,
                    EffectiveDate = effectiveDate,
                    Limits = over.Select(l => new
                    {
                        l.Limit.Id,
                        l.Limit.ProgramName,
                        l.Limit.CarrierName,
                        LineOfBusiness = l.Limit.LineOfBusiness.ToString(),
                        l.Limit.StateCode,
                        l.Limit.BinderReference,
                        l.Limit.PeriodStart,
                        l.Limit.PeriodEnd,
                        l.Limit.PremiumLimit,
                        l.Limit.WrittenPremium,
                        l.QuotePremium,
                        l.ProjectedWrittenPremium,
                        l.ProjectedUtilizationPercent,
                    }),
                }),
                null),
            currentUserPermissions,
            currentUserId,
            ct);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("BINDER_CAPACITY_EXCEEDED", $"{value.Message} The bind was sent to the authority approval queue. {authority.Message}");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private IQueryable<BinderCapacityLimit> BaseQuery() =>
        _db.Set<BinderCapacityLimit>()
            .Include(l => l.ProgramCarrierLineOfBusiness)
                .ThenInclude(lob => lob.ProgramCarrier)
                    .ThenInclude(pc => pc.ProgramConfiguration)
            .Include(l => l.ProgramCarrierLineOfBusiness)
                .ThenInclude(lob => lob.ProgramCarrier)
                    .ThenInclude(pc => pc.Carrier);

    private async Task<BinderCapacityUtilizationDto> MapWithUtilizationAsync(BinderCapacityLimit limit, CancellationToken ct)
    {
        var (written, policyCount) = await GetWrittenPremiumAsync(limit, ct);
        var lob = limit.ProgramCarrierLineOfBusiness;
        return new BinderCapacityUtilizationDto(
            limit.Id,
            limit.ProgramCarrierLineOfBusinessId,
            lob.ProgramCarrier.ProgramConfigurationId,
            lob.ProgramCarrier.ProgramConfiguration?.Name ?? string.Empty,
            lob.ProgramCarrier.CarrierId,
            lob.ProgramCarrier.Carrier?.Name ?? string.Empty,
            lob.LineOfBusiness,
            limit.StateCode,
            limit.BinderReference,
            limit.PeriodStart,
            limit.PeriodEnd,
            limit.PremiumLimit,
            limit.PremiumBasis,
            limit.WarnAtPercent,
            limit.BlockAtPercent,
            limit.IsActive,
            limit.Notes,
            written,
            limit.PremiumLimit - written,
            Percent(written, limit.PremiumLimit),
            policyCount,
            StatusFor(written, limit));
    }

    private async Task<(decimal Written, int PolicyCount)> GetWrittenPremiumAsync(BinderCapacityLimit limit, CancellationToken ct)
    {
        var programId = limit.ProgramCarrierLineOfBusiness.ProgramCarrier.ProgramConfigurationId;
        var carrierId = limit.ProgramCarrierLineOfBusiness.ProgramCarrier.CarrierId;
        var lineOfBusiness = limit.ProgramCarrierLineOfBusiness.LineOfBusiness;
        var stateCode = limit.StateCode;

        var rows = await (
                from invoice in _db.Set<Invoice>()
                join transaction in _db.Set<PolicyTransaction>() on invoice.PolicyTransactionId equals transaction.Id
                where invoice.Status != "Voided"
                    && !transaction.IsDeleted
                    && !transaction.Policy.IsDeleted
                    && transaction.Policy.ProgramId == programId
                    && transaction.Policy.CarrierId == carrierId
                    && transaction.Policy.LineOfBusiness == lineOfBusiness
                    && transaction.Policy.EffectiveDate >= limit.PeriodStart
                    && transaction.Policy.EffectiveDate <= limit.PeriodEnd
                    && (stateCode == null || transaction.Policy.Submission.Insured.State.ToUpper() == stateCode)
                select new { transaction.PolicyId, invoice.GrossPremium, invoice.CommissionAmount })
            .ToListAsync(ct);

        var written = rows.Sum(r => limit.PremiumBasis == BinderCapacityPremiumBasis.NetOfCommission
            ? r.GrossPremium - r.CommissionAmount
            : r.GrossPremium);
        return (decimal.Round(written, 2), rows.Select(r => r.PolicyId).Distinct().Count());
    }

    private async Task<(string Code, string Message)?> ValidateAsync(Guid? id, UpsertBinderCapacityLimitRequest request, CancellationToken ct)
    {
        var lobExists = await _db.Set<ProgramCarrierLineOfBusiness>()
            .AnyAsync(l => l.Id == request.ProgramCarrierLineOfBusinessId, ct);
        if (!lobExists)
            return ("PROGRAM_CARRIER_LOB_NOT_FOUND", "Choose the program, carrier and line of business this binder section covers.");

        var stateCode = NormalizeState(request.StateCode);
        if (stateCode is not null && (stateCode.Length != 2 || !stateCode.All(char.IsLetter)))
            return ("INVALID_STATE", "State must be a two-letter code, or blank for the whole section.");
        if (request.PeriodEnd < request.PeriodStart)
            return ("INVALID_PERIOD", "The binder period must end on or after it starts.");
        if (request.PremiumLimit <= 0)
            return ("INVALID_PREMIUM_LIMIT", "The premium limit must be greater than zero.");
        if (request.WarnAtPercent <= 0 || request.BlockAtPercent <= 0)
            return ("INVALID_THRESHOLD", "Warning and referral thresholds must be greater than zero.");
        if (request.WarnAtPercent > request.BlockAtPercent)
            return ("INVALID_THRESHOLD", "The warning threshold must not be above the referral threshold.");
        if (request.BlockAtPercent > 200)
            return ("INVALID_THRESHOLD", "The referral threshold cannot be above 200% of the limit.");
        if (!Enum.IsDefined(request.PremiumBasis))
            return ("INVALID_PREMIUM_BASIS", "Choose gross or net-of-commission premium.");

        if (request.IsActive)
        {
            var overlaps = await _db.Set<BinderCapacityLimit>()
                .AnyAsync(l => l.Id != id
                    && l.IsActive
                    && l.ProgramCarrierLineOfBusinessId == request.ProgramCarrierLineOfBusinessId
                    && l.StateCode == stateCode
                    && l.PeriodStart <= request.PeriodEnd
                    && l.PeriodEnd >= request.PeriodStart, ct);
            if (overlaps)
                return ("BINDER_CAPACITY_LIMIT_OVERLAP", "An active limit for this section and state already covers part of this period.");
        }

        return null;
    }

    private static void Apply(BinderCapacityLimit limit, UpsertBinderCapacityLimitRequest request)
    {
        limit.ProgramCarrierLineOfBusinessId = request.ProgramCarrierLineOfBusinessId;
        limit.StateCode = NormalizeState(request.StateCode);
        limit.BinderReference = string.IsNullOrWhiteSpace(request.BinderReference) ? null : request.BinderReference.Trim();
        limit.PeriodStart = request.PeriodStart;
        limit.PeriodEnd = request.PeriodEnd;
        limit.PremiumLimit = request.PremiumLimit;
        limit.PremiumBasis = request.PremiumBasis;
        limit.WarnAtPercent = request.WarnAtPercent;
        limit.BlockAtPercent = request.BlockAtPercent;
        limit.IsActive = request.IsActive;
        limit.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
    }

    public static decimal PremiumOnBasis(decimal grossPremium, decimal carrierCommissionRate, BinderCapacityPremiumBasis basis)
        => basis == BinderCapacityPremiumBasis.NetOfCommission
            ? decimal.Round(grossPremium - grossPremium * carrierCommissionRate, 2, MidpointRounding.AwayFromZero)
            : grossPremium;

    public static decimal Percent(decimal written, decimal limit)
        => limit <= 0 ? 0 : decimal.Round(written / limit * 100m, 2, MidpointRounding.AwayFromZero);

    public static BinderCapacityStatus StatusFor(decimal written, BinderCapacityLimit limit)
    {
        if (limit.PremiumLimit <= 0)
            return BinderCapacityStatus.Ok;
        var percent = written / limit.PremiumLimit * 100m;
        if (percent > limit.BlockAtPercent)
            return BinderCapacityStatus.OverLimit;
        if (percent >= limit.WarnAtPercent)
            return BinderCapacityStatus.Warning;
        return BinderCapacityStatus.Ok;
    }

    private static string? BuildMessage(IReadOnlyList<BinderCapacityQuoteImpactDto> impacts, BinderCapacityStatus overall)
    {
        if (impacts.Count == 0)
            return null;

        var worst = impacts
            .Where(i => i.ProjectedStatus == overall)
            .OrderByDescending(i => i.ProjectedUtilizationPercent)
            .First();
        var scope = Describe(worst.Limit);
        var projected = worst.ProjectedWrittenPremium.ToString("C0", Usd);
        var limit = worst.Limit.PremiumLimit.ToString("C0", Usd);
        var percent = worst.ProjectedUtilizationPercent.ToString("0.#", CultureInfo.InvariantCulture);

        return overall switch
        {
            BinderCapacityStatus.OverLimit =>
                $"Binding this quote takes {scope} to {projected} of its {limit} limit ({percent}%), past the {worst.Limit.BlockAtPercent:0.#}% referral point.",
            BinderCapacityStatus.Warning =>
                $"Binding this quote takes {scope} to {projected} of its {limit} limit ({percent}%).",
            _ => $"{scope} will be at {percent}% of its {limit} limit after this bind.",
        };
    }

    private static string Describe(BinderCapacityUtilizationDto limit)
    {
        var name = string.IsNullOrWhiteSpace(limit.BinderReference)
            ? $"{limit.CarrierName} {limit.LineOfBusiness}"
            : limit.BinderReference!;
        return limit.StateCode is null ? $"binder {name}" : $"binder {name} ({limit.StateCode})";
    }

    private static string? NormalizeState(string? state)
        => string.IsNullOrWhiteSpace(state) ? null : state.Trim().ToUpperInvariant();

    private static Result<T> NotFound<T>()
        => Result<T>.Failure("BINDER_CAPACITY_LIMIT_NOT_FOUND", "Binder capacity limit was not found.");
}
