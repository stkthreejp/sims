using Microsoft.EntityFrameworkCore;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Enums;
using InvoiceLine = SIMS.Application.DTOs.Accounting.InvoiceLine;

namespace SIMS.Application.Services;

public class FeeCalculationService : IFeeCalculationService
{
    private readonly IServiceProvider _sp;
    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public FeeCalculationService(IServiceProvider sp) => _sp = sp;

    public async Task<FeeCalculationResult> CalculateAsync(PolicyContext ctx, CancellationToken ct = default)
    {
        ctx = NormalizeContext(ctx);
        var db = Db;

        // Step 1: Resolve all candidate rules matching scope + effective date
        var candidates = await db.Set<FeeRuleVersion>()
            .Include(v => v.FeeDefinition)
            .Include(v => v.PremiumBrackets)
            .Where(v =>
                (v.ProgramConfigurationId == null || v.ProgramConfigurationId == ctx.ProgramConfigurationId) &&
                (v.CarrierId == null || v.CarrierId == ctx.CarrierId) &&
                (v.CompanyId == null || v.CompanyId == ctx.CompanyId) &&
                (v.ProducerId == null || v.ProducerId == ctx.ProducerId) &&
                (v.LineOfBusiness == null || v.LineOfBusiness == ctx.LineOfBusiness) &&
                (v.StateCode == null || v.StateCode == ctx.StateCode) &&
                (v.City == null || v.City == ctx.City) &&
                (v.LicenseType == null || v.LicenseType == ctx.LicenseType) &&
                v.EffectiveDate <= ctx.EffectiveDate &&
                (v.DisabledDate == null || v.DisabledDate > ctx.EffectiveDate) &&
                v.SendToAccounting &&
                v.ApplyAutomatically)
            .ToListAsync(ct);

        // Per fee_definition_id, keep the most-specific (most non-null scope dims), then most-recent
        var resolved = candidates
            .GroupBy(v => v.FeeDefinitionId)
            .Select(g => g
                .OrderByDescending(v => Specificity(v))
                .ThenByDescending(v => v.EffectiveDate)
                .First())
            .ToList();

        // Step 2: Filter exclusions
        resolved = resolved
            .Where(v => !(v.ExcludeOnEndorsements && ctx.IsEndorsement))
            .Where(v => !(v.ExcludeOnRenewal && IsTransaction(ctx, "Renewal")))
            .Where(v => !(v.ExcludeOnOriginalBinder && ctx.IsOriginalBinder))
            .Where(v => !(v.ExcludeOnMultiCarrierPolicy && ctx.IsMultiCarrierPolicy))
            .Where(v => !(v.ApplyWhenPackagePolicyOnly && !ctx.IsPackagePolicy))
            .Where(v => !(v.DoNotApplyWhenPackagePolicyOnly && ctx.IsPackagePolicy))
            .Where(v => !(v.OnlyAppliesToIssuanceState && v.StateCode != null && !string.Equals(v.StateCode, ctx.StateCode, StringComparison.OrdinalIgnoreCase)))
            .Where(v => !(v.AppliesToFlatCancellations && !ctx.IsFlatCancellation))
            .Where(v => !(v.StateCountMin.HasValue && ctx.StateCount < v.StateCountMin.Value))
            .Where(v => !(v.StateCountMax.HasValue && ctx.StateCount > v.StateCountMax.Value))
            .Where(v => !IsExcludedTransactionType(v, ctx.TransactionType))
            .Where(v => !(v.ExcludeWhenNotFiling && !ctx.IsFilingState))
            .ToList();

        // Step 2b: Return premium and reinstatement (WS11). Fees are fully earned, so a return
        // (negative premium) or a cancellation/reinstatement only moves the government charges
        // that follow premium (SL tax, stamping). Flat-cancellation fees keep their own rule.
        var isReturn = ctx.GrossPremium < 0m;
        var governmentChargesOnly = isReturn
            || IsTransaction(ctx, "Cancellation")
            || IsTransaction(ctx, "Reinstatement");
        if (governmentChargesOnly)
        {
            resolved = resolved
                .Where(v => (IsGovernmentCharge(v.FeeDefinition.FeeCategory) && !v.FullyEarned)
                    || (v.AppliesToFlatCancellations && ctx.IsFlatCancellation))
                .ToList();
        }

        // Step 3: Filter premium thresholds (on the size of the premium, so a return
        // reverses the same fees its original charge carried)
        var thresholdPremium = Math.Abs(ctx.GrossPremium);
        resolved = resolved
            .Where(v => v.PremiumMinThreshold == null || thresholdPremium >= v.PremiumMinThreshold)
            .Where(v => v.PremiumMaxThreshold == null || thresholdPremium <= v.PremiumMaxThreshold)
            .ToList();

        // Step 4: Load non-taxable state overrides for all resolved fee definitions
        var feeDefIds = resolved.Select(v => v.FeeDefinitionId).ToList();
        var normalizedStateCode = ctx.StateCode?.Trim().ToUpperInvariant();
        var nonTaxableOverrides = (await db.Set<FeeStateTaxability>()
            .Where(s => feeDefIds.Contains(s.FeeDefinitionId) && s.StateCode == normalizedStateCode && !s.IsTaxable)
            .Select(s => s.FeeDefinitionId)
            .ToListAsync(ct))
            .ToHashSet();

        // Step 5: Sort ascending by calculation_order and compute each fee
        var sortedRules = resolved
            .OrderBy(v => v.FeeDefinition.CalculationOrder)
            .ToList();

        var lines = new List<InvoiceLine>();
        decimal taxableBase = ctx.GrossPremium;

        foreach (var rule in sortedRules)
        {
            var def = rule.FeeDefinition;

            // Taxes use taxableBase (premium + all previously-calculated taxable fees).
            // All other fees use gross premium. Case-insensitive so a "tax"/"TAX" category
            // can't silently escape the taxable base (WS5-R Batch 1, A1.3).
            var signedBase = string.Equals(def.FeeCategory, "Tax", StringComparison.OrdinalIgnoreCase)
                ? taxableBase
                : ctx.GrossPremium;
            // Returns compute on the size of the base and flip the sign at the end, so
            // caps and rounding mirror the original charge (WS11 fee-engine negative guard).
            var sign = isReturn && !(rule.AppliesToFlatCancellations && ctx.IsFlatCancellation) ? -1m : 1m;
            var calcBase = sign < 0 ? Math.Abs(signedBase) : signedBase;

            // Fail loud on an unknown calc type rather than silently charging $0
            // (WS5-R Batch 1, A1.3). CreateVersion whitelists CalcType, so this is a
            // defense-in-depth guard against mis-seeded data.
            var raw = rule.CalcType switch
            {
                "Flat" => rule.FlatAmount ?? 0m,
                "Percent" => calcBase * (rule.PercentRate ?? 0m),
                "Stratified" => ComputeStratified(calcBase, rule.PremiumBrackets.ToList()),
                _ => throw new InvalidOperationException($"Unsupported fee calc type '{rule.CalcType}' on fee definition '{def.Code}'.")
            };

            // Apply minimum (not on returns/reinstatements: the minimum was charged up front)
            if (!governmentChargesOnly && rule.MinimumAmount.HasValue && raw < rule.MinimumAmount.Value)
                raw = rule.MinimumAmount.Value;

            // Apply max $
            if (rule.MaxAmount.HasValue && raw > rule.MaxAmount.Value)
                raw = rule.MaxAmount.Value;

            // Apply max %
            if (rule.MaxPercent.HasValue)
            {
                var maxByPct = calcBase * rule.MaxPercent.Value;
                if (raw > maxByPct) raw = maxByPct;
            }

            // Multiply by locations/vehicles
            if (rule.MultiplyByLocations) raw *= ctx.LocationCount;
            if (rule.MultiplyByVehicles) raw *= ctx.VehicleCount;

            // Round
            raw = ApplyRounding(raw, rule.RoundingMode) * sign;

            // Is this fee taxable in the policy's state?
            bool effectivelyTaxable = def.IsTaxable && !nonTaxableOverrides.Contains(def.Id);

            var line = new InvoiceLine(
                FeeRuleVersionId: rule.Id,
                FeeCode: def.Code,
                FeeDisplayName: def.DisplayName,
                FeeCategory: def.FeeCategory,
                Amount: raw,
                IsTaxable: effectivelyTaxable,
                PayableRouting: rule.PayableRouting,
                PayablePayeeId: rule.PayablePayeeId,
                LedgerAccountId: def.LedgerAccountId
            );

            lines.Add(line);

            // Update taxable base for downstream taxes
            if (effectivelyTaxable)
                taxableBase += raw;
        }

        return new FeeCalculationResult(lines);
    }

    private static int Specificity(FeeRuleVersion v) =>
        (v.CompanyId != null ? 1 : 0) +
        (v.ProgramConfigurationId != null ? 1 : 0) +
        (v.CarrierId != null ? 1 : 0) +
        (v.ProducerId != null ? 1 : 0) +
        (v.LineOfBusiness != null ? 1 : 0) +
        (v.StateCode != null ? 1 : 0) +
        (v.City != null ? 1 : 0) +
        (v.LicenseType != null ? 1 : 0);

    private static PolicyContext NormalizeContext(PolicyContext ctx) =>
        ctx with
        {
            StateCode = string.IsNullOrWhiteSpace(ctx.StateCode) ? ctx.StateCode : ctx.StateCode.Trim().ToUpperInvariant(),
            LineOfBusiness = NormalizeLineOfBusiness(ctx.LineOfBusiness)
        };

    private static string? NormalizeLineOfBusiness(string? lineOfBusiness)
    {
        if (string.IsNullOrWhiteSpace(lineOfBusiness))
            return null;

        var normalized = lineOfBusiness.Trim();
        var enumName = Enum.GetNames<PolicyLineOfBusiness>()
            .FirstOrDefault(name => string.Equals(name, normalized, StringComparison.OrdinalIgnoreCase));

        return enumName ?? normalized;
    }

    private static bool IsGovernmentCharge(string? feeCategory) =>
        string.Equals(feeCategory, "Tax", StringComparison.OrdinalIgnoreCase)
        || string.Equals(feeCategory, "StampingFee", StringComparison.OrdinalIgnoreCase);

    private static bool IsTransaction(PolicyContext ctx, string transactionType) =>
        string.Equals(ctx.TransactionType, transactionType, StringComparison.OrdinalIgnoreCase);

    private static bool IsExcludedTransactionType(FeeRuleVersion rule, string transactionType) =>
        !string.IsNullOrWhiteSpace(rule.ExcludedPolicyTransactionTypes) &&
        rule.ExcludedPolicyTransactionTypes
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(t => string.Equals(t, transactionType, StringComparison.OrdinalIgnoreCase));

    private static decimal ComputeStratified(decimal premium, List<FeePremiumBracket> brackets)
    {
        decimal total = 0m;
        foreach (var bracket in brackets.OrderBy(b => b.TierFrom))
        {
            if (premium <= bracket.TierFrom) break;
            var tierMax = bracket.TierTo ?? decimal.MaxValue;
            var slice = Math.Min(premium, tierMax) - bracket.TierFrom;
            total += slice * bracket.PercentRate;
        }
        return total;
    }

    private static decimal ApplyRounding(decimal amount, string mode) => mode switch
    {
        "NearestCent" => Math.Round(amount, 2, MidpointRounding.AwayFromZero),
        "RoundUp" => Math.Ceiling(amount * 100) / 100,
        "RoundDown" => Math.Floor(amount * 100) / 100,
        "NearestDollar" => Math.Round(amount, 0, MidpointRounding.AwayFromZero),
        "RoundUpDollar" => Math.Ceiling(amount),
        "RoundDownDollar" => Math.Floor(amount),
        _ => Math.Round(amount, 2, MidpointRounding.AwayFromZero)
    };
}
