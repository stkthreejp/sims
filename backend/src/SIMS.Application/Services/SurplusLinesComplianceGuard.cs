using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>What the surplus-lines guard checks a bind, issue or endorsement against.</summary>
public sealed record SurplusLinesGuardContext(
    string? HomeState,
    Guid? ProgramId,
    Guid? CarrierId,
    PolicyLineOfBusiness LineOfBusiness,
    DateOnly AsOf,
    decimal GrossPremium,
    int? CompanyId = null,
    int? ProducerId = null,
    int LocationCount = 1,
    int VehicleCount = 1,
    bool IsEndorsement = false);

/// <summary>
/// WS12 surplus-lines fail-closed guard. A policy may only be bound, issued or endorsed when an
/// active <see cref="SurplusLinesStateSetup"/> covers the SL home state (the insured's state) for
/// its program, carrier and line of business. When that setup says SMM files in the state
/// (<see cref="SurplusLinesStateSetup.FilingRequired"/>), the filing license must be valid on the
/// date, the linked SL tax (and stamping, if linked) fee definitions must be the right category,
/// and the fee engine must actually produce those lines for this premium, so a missing or
/// mis-scoped fee rule can never silently drop SL tax from the invoice.
/// </summary>
public static class SurplusLinesComplianceGuard
{
    public const string TaxCategory = "Tax";
    public const string StampingCategory = "StampingFee";

    public static async Task<Result<SurplusLinesStateSetup>> EvaluateAsync(
        DbContext db,
        IFeeCalculationService feeCalculation,
        SurplusLinesGuardContext ctx,
        string action,
        CancellationToken ct = default)
    {
        var state = ctx.HomeState?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(state))
            return Result<SurplusLinesStateSetup>.Failure("SL_HOME_STATE_MISSING",
                $"The insured has no state on file, so the surplus lines home state can't be determined. Add the insured's state before {action}.");

        var candidates = await db.Set<SurplusLinesStateSetup>()
            .Include(s => s.SurplusLinesTaxFeeDefinition)
            .Include(s => s.StampingFeeDefinition)
            .Include(s => s.CompanyLicense)
            .Where(s => s.IsActive && !s.IsDeleted)
            .ToListAsync(ct);
        var setup = SurplusLinesSetupResolver.Resolve(candidates, state, ctx.ProgramId, ctx.CarrierId, ctx.LineOfBusiness, ctx.AsOf);
        if (setup == null)
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_SETUP_MISSING",
                $"No active surplus lines setup covers {state} for this program, carrier and line of business on {ctx.AsOf:MM/dd/yyyy}. Add one under Admin > Surplus Lines before {action}.");

        // A state where SMM does not file (the producing broker files) carries no SL tax on our invoice.
        if (!setup.FilingRequired)
            return Result<SurplusLinesStateSetup>.Success(setup);

        var licenseFailure = CheckLicense(setup, state, ctx.AsOf, action);
        if (licenseFailure != null)
            return Result<SurplusLinesStateSetup>.Failure(licenseFailure.Value.Code, licenseFailure.Value.Message);

        var taxDef = setup.SurplusLinesTaxFeeDefinition;
        if (taxDef == null)
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_TAX_NOT_LINKED",
                $"The {state} surplus lines setup requires filing but has no SL tax fee linked. Link the {state} SL tax fee before {action}.");
        if (!IsCategory(taxDef.FeeCategory, TaxCategory))
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_TAX_WRONG_CATEGORY",
                $"The fee linked as the {state} SL tax ({taxDef.Code}) is category '{taxDef.FeeCategory}', not Tax. Link the SL tax fee before {action}.");
        var stampingDef = setup.StampingFeeDefinition;
        if (stampingDef != null && !IsCategory(stampingDef.FeeCategory, StampingCategory))
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_STAMPING_WRONG_CATEGORY",
                $"The fee linked as the {state} stamping fee ({stampingDef.Code}) is category '{stampingDef.FeeCategory}', not StampingFee. Link the stamping fee before {action}.");

        // Only a charge can be checked against the fee engine; returns reverse what was charged.
        if (ctx.GrossPremium <= 0m)
            return Result<SurplusLinesStateSetup>.Success(setup);

        var fees = await feeCalculation.CalculateAsync(new PolicyContext(
            EffectiveDate: ctx.AsOf,
            GrossPremium: ctx.GrossPremium,
            StateCode: state,
            IsEndorsement: ctx.IsEndorsement,
            IsFilingState: true,
            CarrierId: ctx.CarrierId,
            CompanyId: ctx.CompanyId,
            ProducerId: ctx.ProducerId,
            LineOfBusiness: ctx.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: ctx.LocationCount,
            VehicleCount: ctx.VehicleCount,
            TransactionType: ctx.IsEndorsement ? "Endorsement" : "NewBusiness",
            ProgramConfigurationId: ctx.ProgramId), ct);

        if (!fees.Lines.Any(l => l.FeeCode == taxDef.Code && l.Amount > 0m))
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_TAX_NOT_CHARGED",
                $"The {state} SL tax ({taxDef.Code}) has no active fee rule for this program, carrier and line of business on {ctx.AsOf:MM/dd/yyyy}, so it would not be charged. Add or fix the fee rule before {action}.");
        if (stampingDef != null && !fees.Lines.Any(l => l.FeeCode == stampingDef.Code && l.Amount > 0m))
            return Result<SurplusLinesStateSetup>.Failure("SURPLUS_LINES_STAMPING_NOT_CHARGED",
                $"The {state} stamping fee ({stampingDef.Code}) has no active fee rule for this program, carrier and line of business on {ctx.AsOf:MM/dd/yyyy}, so it would not be charged. Add or fix the fee rule before {action}.");

        return Result<SurplusLinesStateSetup>.Success(setup);
    }

    /// <summary>
    /// The setup that decides whether a quote is a filing-state quote (W17). Null when no setup
    /// covers the state yet; bind then fails closed through <see cref="EvaluateAsync"/>.
    /// </summary>
    public static async Task<SurplusLinesStateSetup?> ResolveSetupAsync(
        DbContext db, string? homeState, Guid? programId, Guid? carrierId, PolicyLineOfBusiness lineOfBusiness, DateOnly asOf, CancellationToken ct = default)
    {
        var state = homeState?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(state))
            return null;
        var candidates = await db.Set<SurplusLinesStateSetup>()
            .Where(s => s.IsActive && !s.IsDeleted)
            .ToListAsync(ct);
        return SurplusLinesSetupResolver.Resolve(candidates, state, programId, carrierId, lineOfBusiness, asOf);
    }

    private static (string Code, string Message)? CheckLicense(SurplusLinesStateSetup setup, string state, DateOnly asOf, string action)
    {
        if (setup.CompanyLicenseId.HasValue)
        {
            var license = setup.CompanyLicense;
            if (license == null || !license.IsActive || license.IsDeleted)
                return ("SURPLUS_LINES_LICENSE_INVALID",
                    $"The surplus lines license linked to the {state} setup is missing or inactive. Fix the license before {action}.");
            if (license.EffectiveDate.HasValue && license.EffectiveDate.Value > asOf)
                return ("SURPLUS_LINES_LICENSE_INVALID",
                    $"The {state} surplus lines license {license.LicenseNumber} is not effective until {license.EffectiveDate.Value:MM/dd/yyyy}. Fix the license before {action}.");
            if (license.ExpirationDate.HasValue && license.ExpirationDate.Value < asOf)
                return ("SURPLUS_LINES_LICENSE_EXPIRED",
                    $"The {state} surplus lines license {license.LicenseNumber} expired on {license.ExpirationDate.Value:MM/dd/yyyy}. Renew it before {action}.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(setup.LicenseNumber))
            return ("SURPLUS_LINES_LICENSE_MISSING",
                $"The {state} surplus lines setup has no filing license. Add the license before {action}.");
        return null;
    }

    internal static bool IsCategory(string? category, string expected) =>
        string.Equals(category?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
