using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SIMS.Application.Common;
using SIMS.Application.DTOs.SurplusLines;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class SurplusLinesSetupAdminService : ISurplusLinesSetupAdminService
{
    private readonly DbContext _db;

    public SurplusLinesSetupAdminService(DbContext db) => _db = db;

    public async Task<IReadOnlyList<SurplusLinesStateSetupDto>> GetAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var query = BaseQuery();
        if (!includeInactive)
            query = query.Where(s => s.IsActive);

        var setups = await query
            .OrderBy(s => s.StateCode)
            .ThenBy(s => s.ProgramConfiguration == null ? string.Empty : s.ProgramConfiguration.Name)
            .ThenBy(s => s.Carrier == null ? string.Empty : s.Carrier.Name)
            .ThenBy(s => s.LineOfBusiness)
            .ThenByDescending(s => s.EffectiveDate)
            .ToListAsync(ct);

        var result = new List<SurplusLinesStateSetupDto>();
        foreach (var setup in setups)
            result.Add(await MapAsync(setup, ct));
        return result;
    }

    public async Task<Result<SurplusLinesStateSetupDto>> GetAsync(Guid id, CancellationToken ct = default)
    {
        var setup = await BaseQuery().SingleOrDefaultAsync(s => s.Id == id, ct);
        return setup is null
            ? Result<SurplusLinesStateSetupDto>.Failure("SURPLUS_LINES_SETUP_NOT_FOUND", "Surplus lines setup was not found.")
            : Result<SurplusLinesStateSetupDto>.Success(await MapAsync(setup, ct));
    }

    public async Task<Result<SurplusLinesStateSetupDto>> CreateAsync(UpsertSurplusLinesStateSetupRequest request, CancellationToken ct = default)
    {
        var validation = await ValidateAsync(request, ct);
        if (validation is not null)
            return Result<SurplusLinesStateSetupDto>.Failure(validation.Value.Code, validation.Value.Message);

        var scope = await ResolveProgramScopeAsync(request, ct);
        if (!scope.IsSuccess)
            return Result<SurplusLinesStateSetupDto>.Failure(scope.ErrorCode!, scope.ErrorMessage!);

        var setup = new SurplusLinesStateSetup();
        Apply(setup, request, scope.Value!.ProgramCarrierLobStateId);

        _db.Set<SurplusLinesStateSetup>().Add(setup);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(setup.Id, ct);
    }

    public async Task<Result<SurplusLinesStateSetupDto>> UpdateAsync(Guid id, UpsertSurplusLinesStateSetupRequest request, CancellationToken ct = default)
    {
        var setup = await _db.Set<SurplusLinesStateSetup>().SingleOrDefaultAsync(s => s.Id == id, ct);
        if (setup is null)
            return Result<SurplusLinesStateSetupDto>.Failure("SURPLUS_LINES_SETUP_NOT_FOUND", "Surplus lines setup was not found.");

        var validation = await ValidateAsync(request, ct);
        if (validation is not null)
            return Result<SurplusLinesStateSetupDto>.Failure(validation.Value.Code, validation.Value.Message);

        var scope = await ResolveProgramScopeAsync(request, ct);
        if (!scope.IsSuccess)
            return Result<SurplusLinesStateSetupDto>.Failure(scope.ErrorCode!, scope.ErrorMessage!);

        Apply(setup, request, scope.Value!.ProgramCarrierLobStateId);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(setup.Id, ct);
    }

    public async Task<Result<SurplusLinesStateSetupDto>> CopyAsync(Guid sourceSetupId, CopySurplusLinesStateSetupRequest request, CancellationToken ct = default)
    {
        var targetState = NormalizeStateCode(request.TargetStateCode);
        if (!targetState.IsSuccess)
            return Result<SurplusLinesStateSetupDto>.Failure(targetState.ErrorCode!, targetState.ErrorMessage!);

        var source = await _db.Set<SurplusLinesStateSetup>().SingleOrDefaultAsync(s => s.Id == sourceSetupId, ct);
        if (source is null)
            return Result<SurplusLinesStateSetupDto>.Failure("SURPLUS_LINES_SETUP_NOT_FOUND", "Source surplus lines setup was not found.");

        if (source.StateCode == targetState.Value)
            return Result<SurplusLinesStateSetupDto>.Failure("SURPLUS_LINES_COPY_SAME_STATE", "Target state must be different from source state.");

        Guid? targetProgramCarrierLobStateId = null;
        if (source.ProgramConfigurationId.HasValue)
        {
            var pathValidation = await ResolveProgramScopeAsync(
                source.ProgramConfigurationId.Value,
                source.CarrierId,
                source.LineOfBusiness,
                targetState.Value!,
                source.EffectiveDate,
                ct);
            if (!pathValidation.IsSuccess)
                return Result<SurplusLinesStateSetupDto>.Failure(pathValidation.ErrorCode!, pathValidation.ErrorMessage!);
            targetProgramCarrierLobStateId = pathValidation.Value!.ProgramCarrierLobStateId;
        }

        var copy = new SurplusLinesStateSetup
        {
            StateCode = targetState.Value!,
            ProgramConfigurationId = source.ProgramConfigurationId,
            CarrierId = source.CarrierId,
            LineOfBusiness = source.LineOfBusiness,
            ProgramCarrierLobStateId = targetProgramCarrierLobStateId,
            EffectiveDate = source.EffectiveDate,
            ExpirationDate = source.ExpirationDate,
            IsActive = source.IsActive,
            FilingRequired = source.FilingRequired,
            LicenseHolderType = source.LicenseHolderType,
            FilingBrokerName = source.FilingBrokerName,
            LicenseNumber = source.LicenseNumber,
            LicenseState = source.LicenseState,
            BrokerAddressLine1 = source.BrokerAddressLine1,
            BrokerAddressLine2 = source.BrokerAddressLine2,
            BrokerCity = source.BrokerCity,
            BrokerState = source.BrokerState,
            BrokerZipCode = source.BrokerZipCode,
            BrokerCountry = source.BrokerCountry,
            StampingWording = source.StampingWording,
            RequiredNoticeText = source.RequiredNoticeText,
            PaperworkNotes = source.PaperworkNotes,
            FilingNotes = source.FilingNotes,
            SurplusLinesTaxFeeDefinitionId = source.SurplusLinesTaxFeeDefinitionId,
            StampingFeeDefinitionId = source.StampingFeeDefinitionId,
            FilingFeeDefinitionId = source.FilingFeeDefinitionId,
            StatePayeeId = source.StatePayeeId,
            FilingPayeeId = source.FilingPayeeId,
            CreateFilingPayable = source.CreateFilingPayable,
            FilingPaymentTermsDays = source.FilingPaymentTermsDays,
            FilingFrequency = source.FilingFrequency,
            FilingDueDayOfMonth = source.FilingDueDayOfMonth,
            FilingMethod = source.FilingMethod,
            FilingPortalUrl = source.FilingPortalUrl,
            RequiredFilingFormsJson = source.RequiredFilingFormsJson,
            DiligentSearchRequired = source.DiligentSearchRequired,
            DiligentSearchNotes = source.DiligentSearchNotes,
            AffidavitRequired = source.AffidavitRequired,
            AffidavitNotes = source.AffidavitNotes
        };

        _db.Set<SurplusLinesStateSetup>().Add(copy);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(copy.Id, ct);
    }

    private IQueryable<SurplusLinesStateSetup> BaseQuery() =>
        _db.Set<SurplusLinesStateSetup>()
            .Include(s => s.ProgramConfiguration)
            .Include(s => s.Carrier)
            .Include(s => s.SurplusLinesTaxFeeDefinition)
            .Include(s => s.StampingFeeDefinition)
            .Include(s => s.FilingFeeDefinition)
            .Include(s => s.StatePayee)
            .Include(s => s.FilingPayee)
            .Include(s => s.CompanyLicense);

    private async Task<(string Code, string Message)?> ValidateAsync(UpsertSurplusLinesStateSetupRequest request, CancellationToken ct)
    {
        var normalizedState = NormalizeStateCode(request.StateCode);
        if (!normalizedState.IsSuccess)
            return ("STATE_CODE_INVALID", "State code must be two characters.");
        if (!NormalizeStateCode(request.LicenseState).IsSuccess)
            return ("LICENSE_STATE_INVALID", "License state must be two characters.");
        if (!NormalizeStateCode(request.BrokerState).IsSuccess)
            return ("BROKER_STATE_INVALID", "Broker state must be two characters.");
        if (request.ExpirationDate.HasValue && request.ExpirationDate.Value < request.EffectiveDate)
            return ("INVALID_DATE_RANGE", "Expiration date cannot be before effective date.");
        // F15: the payee that receives the SL tax payable is the SOT-owned by the linked fee
        // (fee engine drives the payable), so the SL setup no longer requires its own payee.
        if (request.FilingPaymentTermsDays is < 0 or > 365)
            return ("INVALID_PAYMENT_TERMS", "Filing payment terms must be between 0 and 365 days.");
        if (request.FilingDueDayOfMonth is < 1 or > 31)
            return ("INVALID_DUE_DAY", "Filing due day must be between 1 and 31.");
        if (!IsValidJsonArray(request.RequiredFilingFormsJson))
            return ("INVALID_REQUIRED_FORMS", "Required filing forms must be a JSON array.");
        if (string.IsNullOrWhiteSpace(request.LicenseHolderType))
            return ("LICENSE_HOLDER_REQUIRED", "License holder type is required.");
        if (string.IsNullOrWhiteSpace(request.FilingBrokerName))
            return ("FILING_BROKER_REQUIRED", "Filing broker name is required.");
        if (string.IsNullOrWhiteSpace(request.LicenseNumber))
            return ("LICENSE_NUMBER_REQUIRED", "License number is required.");

        if (request.ProgramConfigurationId.HasValue)
        {
            var programExists = await _db.Set<ProgramConfiguration>()
                .AnyAsync(p => p.Id == request.ProgramConfigurationId.Value && p.IsActive, ct);
            if (!programExists)
                return ("PROGRAM_NOT_FOUND", "Program was not found.");
        }

        if (request.CarrierId.HasValue)
        {
            var carrierExists = await _db.Set<Carrier>()
                .AnyAsync(c => c.Id == request.CarrierId.Value, ct);
            if (!carrierExists)
                return ("CARRIER_NOT_FOUND", "Carrier was not found.");
        }

        if (request.CompanyLicenseId.HasValue)
        {
            var licenseExists = await _db.Set<CompanyLicense>()
                .AnyAsync(l => l.Id == request.CompanyLicenseId.Value && l.IsActive, ct);
            if (!licenseExists)
                return ("COMPANY_LICENSE_NOT_FOUND", "The selected company license was not found or is inactive.");
        }

        if (request.ProgramConfigurationId.HasValue)
        {
            var pathValidation = await ResolveProgramScopeAsync(
                request.ProgramConfigurationId.Value,
                request.CarrierId,
                request.LineOfBusiness,
                normalizedState.Value!,
                request.EffectiveDate,
                ct);
            if (!pathValidation.IsSuccess)
                return (pathValidation.ErrorCode!, pathValidation.ErrorMessage!);
        }

        var feeIds = new[]
            {
                request.SurplusLinesTaxFeeDefinitionId,
                request.StampingFeeDefinitionId,
                request.FilingFeeDefinitionId
            }
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        if (feeIds.Count > 0)
        {
            var foundFeeCount = await _db.Set<FeeDefinition>()
                .CountAsync(f => feeIds.Contains(f.Id), ct);
            if (foundFeeCount != feeIds.Count)
                return ("FEE_DEFINITION_NOT_FOUND", "One or more linked fee definitions were not found.");
        }

        // W19: the SL tax and stamping links must point at fees of the right category, so the
        // bind-time fail-closed check can't be satisfied by the wrong fee.
        if (request.FilingRequired && !request.SurplusLinesTaxFeeDefinitionId.HasValue)
            return ("SURPLUS_LINES_TAX_REQUIRED", "Link the state's SL tax fee when filing is required.");
        if (request.SurplusLinesTaxFeeDefinitionId.HasValue)
        {
            var taxCategory = await _db.Set<FeeDefinition>()
                .Where(f => f.Id == request.SurplusLinesTaxFeeDefinitionId.Value)
                .Select(f => f.FeeCategory)
                .FirstOrDefaultAsync(ct);
            if (!SurplusLinesComplianceGuard.IsCategory(taxCategory, SurplusLinesComplianceGuard.TaxCategory))
                return ("SURPLUS_LINES_TAX_WRONG_CATEGORY", "The SL tax fee must be a Tax category fee.");
        }
        if (request.StampingFeeDefinitionId.HasValue)
        {
            var stampingCategory = await _db.Set<FeeDefinition>()
                .Where(f => f.Id == request.StampingFeeDefinitionId.Value)
                .Select(f => f.FeeCategory)
                .FirstOrDefaultAsync(ct);
            if (!SurplusLinesComplianceGuard.IsCategory(stampingCategory, SurplusLinesComplianceGuard.StampingCategory))
                return ("SURPLUS_LINES_STAMPING_WRONG_CATEGORY", "The stamping fee must be a StampingFee category fee.");
        }

        if (!request.CreateFilingPayable && request.StatePayeeId.HasValue)
        {
            var payeeExists = await _db.Set<Payee>()
                .AnyAsync(p => p.Id == request.StatePayeeId.Value && p.TenantId == 1 && p.IsActive, ct);
            if (!payeeExists)
                return ("STATE_PAYEE_NOT_FOUND", "State payable recipient was not found or inactive.");
        }

        if (request.CreateFilingPayable && request.FilingPayeeId.HasValue)
        {
            var payeeExists = await _db.Set<Payee>()
                .AnyAsync(p => p.Id == request.FilingPayeeId.Value && p.TenantId == 1 && p.IsActive, ct);
            if (!payeeExists)
                return ("FILING_PAYEE_NOT_FOUND", "Filing payee was not found or inactive.");
        }

        return null;
    }

    private async Task<Result<ResolvedSurplusLinesProgramScope>> ResolveProgramScopeAsync(UpsertSurplusLinesStateSetupRequest request, CancellationToken ct)
    {
        if (!request.ProgramConfigurationId.HasValue)
            return Result<ResolvedSurplusLinesProgramScope>.Success(new(null));

        var stateCode = NormalizeStateCode(request.StateCode);
        return !stateCode.IsSuccess
            ? Result<ResolvedSurplusLinesProgramScope>.Failure(stateCode.ErrorCode!, stateCode.ErrorMessage!)
            : await ResolveProgramScopeAsync(
                request.ProgramConfigurationId.Value,
                request.CarrierId,
                request.LineOfBusiness,
                stateCode.Value!,
                request.EffectiveDate,
                ct);
    }

    private async Task<Result<ResolvedSurplusLinesProgramScope>> ResolveProgramScopeAsync(
        Guid programConfigurationId,
        Guid? carrierId,
        PolicyLineOfBusiness? lineOfBusiness,
        string stateCode,
        DateOnly effectiveDate,
        CancellationToken ct)
    {
        if (!carrierId.HasValue || !lineOfBusiness.HasValue)
        {
            return Result<ResolvedSurplusLinesProgramScope>.Failure(
                "INVALID_PROGRAM_SETUP_PATH",
                "Program-scoped surplus lines setup requires an active Program carrier, line of business, and state.");
        }

        var programState = await _db.Set<ProgramCarrierLobState>()
            .Where(s =>
                s.StateCode == stateCode &&
                s.IsActive &&
                !s.IsDeleted &&
                s.EffectiveDate <= effectiveDate &&
                (s.ExpirationDate == null || s.ExpirationDate >= effectiveDate) &&
                s.ProgramCarrierLineOfBusiness.IsActive &&
                !s.ProgramCarrierLineOfBusiness.IsDeleted &&
                s.ProgramCarrierLineOfBusiness.EffectiveDate <= effectiveDate &&
                (s.ProgramCarrierLineOfBusiness.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ExpirationDate >= effectiveDate) &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.IsActive &&
                !s.ProgramCarrierLineOfBusiness.ProgramCarrier.IsDeleted &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.ProgramConfigurationId == programConfigurationId &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.CarrierId == carrierId.Value &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.EffectiveDate <= effectiveDate &&
                (s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate >= effectiveDate) &&
                s.ProgramCarrierLineOfBusiness.LineOfBusiness == lineOfBusiness.Value)
            .Select(s => new { s.Id })
            .FirstOrDefaultAsync(ct);

        return programState is null
            ? Result<ResolvedSurplusLinesProgramScope>.Failure("INVALID_PROGRAM_SETUP_PATH", "Selected program, carrier, line of business, and state are not active in Program setup.")
            : Result<ResolvedSurplusLinesProgramScope>.Success(new(programState.Id));
    }

    private static void Apply(SurplusLinesStateSetup setup, UpsertSurplusLinesStateSetupRequest request, Guid? programCarrierLobStateId)
    {
        setup.StateCode = NormalizeStateCode(request.StateCode).Value!;
        setup.ProgramConfigurationId = request.ProgramConfigurationId;
        setup.CarrierId = request.CarrierId;
        setup.LineOfBusiness = request.LineOfBusiness;
        setup.ProgramCarrierLobStateId = request.ProgramConfigurationId.HasValue ? programCarrierLobStateId : null;
        setup.EffectiveDate = request.EffectiveDate;
        setup.ExpirationDate = request.ExpirationDate;
        setup.IsActive = request.IsActive;
        setup.FilingRequired = request.FilingRequired;
        setup.CompanyLicenseId = request.CompanyLicenseId;
        setup.LicenseHolderType = TrimToEmpty(request.LicenseHolderType);
        setup.FilingBrokerName = TrimToEmpty(request.FilingBrokerName);
        setup.LicenseNumber = TrimToEmpty(request.LicenseNumber);
        setup.LicenseState = NormalizeStateCode(request.LicenseState).Value!;
        setup.BrokerAddressLine1 = TrimToEmpty(request.BrokerAddressLine1);
        setup.BrokerAddressLine2 = TrimToNull(request.BrokerAddressLine2);
        setup.BrokerCity = TrimToEmpty(request.BrokerCity);
        setup.BrokerState = NormalizeStateCode(request.BrokerState).Value!;
        setup.BrokerZipCode = TrimToEmpty(request.BrokerZipCode);
        setup.BrokerCountry = string.IsNullOrWhiteSpace(request.BrokerCountry) ? "USA" : request.BrokerCountry.Trim().ToUpperInvariant();
        setup.StampingWording = TrimToNull(request.StampingWording);
        setup.RequiredNoticeText = TrimToNull(request.RequiredNoticeText);
        setup.PaperworkNotes = TrimToNull(request.PaperworkNotes);
        setup.FilingNotes = TrimToNull(request.FilingNotes);
        setup.SurplusLinesTaxFeeDefinitionId = request.SurplusLinesTaxFeeDefinitionId;
        setup.StampingFeeDefinitionId = request.StampingFeeDefinitionId;
        setup.FilingFeeDefinitionId = request.FilingFeeDefinitionId;
        setup.StatePayeeId = request.CreateFilingPayable ? null : request.StatePayeeId;
        setup.FilingPayeeId = request.CreateFilingPayable ? request.FilingPayeeId : null;
        setup.CreateFilingPayable = request.CreateFilingPayable;
        setup.FilingPaymentTermsDays = request.FilingPaymentTermsDays;
        setup.FilingFrequency = TrimToNull(request.FilingFrequency);
        setup.FilingDueDayOfMonth = request.FilingDueDayOfMonth;
        setup.FilingMethod = TrimToNull(request.FilingMethod);
        setup.FilingPortalUrl = TrimToNull(request.FilingPortalUrl);
        setup.RequiredFilingFormsJson = NormalizeJsonArray(request.RequiredFilingFormsJson);
        setup.DiligentSearchRequired = request.DiligentSearchRequired;
        setup.DiligentSearchNotes = TrimToNull(request.DiligentSearchNotes);
        setup.AffidavitRequired = request.AffidavitRequired;
        setup.AffidavitNotes = TrimToNull(request.AffidavitNotes);
    }

    private static Result<string> NormalizeStateCode(string stateCode)
    {
        if (string.IsNullOrWhiteSpace(stateCode))
            return Result<string>.Failure("STATE_CODE_REQUIRED", "State code is required.");

        var normalized = stateCode.Trim().ToUpperInvariant();
        return normalized.Length == 2
            ? Result<string>.Success(normalized)
            : Result<string>.Failure("STATE_CODE_INVALID", "State code must be two characters.");
    }

    private async Task<SurplusLinesStateSetupDto> MapAsync(SurplusLinesStateSetup setup, CancellationToken ct) =>
        new(
            setup.Id,
            setup.StateCode,
            setup.ProgramConfigurationId,
            setup.ProgramConfiguration?.Name,
            setup.CarrierId,
            setup.Carrier?.Name,
            setup.LineOfBusiness,
            setup.LineOfBusiness.HasValue ? GetLobLabel(setup.LineOfBusiness.Value) : null,
            setup.ProgramCarrierLobStateId,
            setup.EffectiveDate,
            setup.ExpirationDate,
            setup.IsActive,
            setup.FilingRequired,
            setup.LicenseHolderType,
            setup.FilingBrokerName,
            setup.LicenseNumber,
            setup.LicenseState,
            setup.BrokerAddressLine1,
            setup.BrokerAddressLine2,
            setup.BrokerCity,
            setup.BrokerState,
            setup.BrokerZipCode,
            setup.BrokerCountry,
            setup.StampingWording,
            setup.RequiredNoticeText,
            setup.PaperworkNotes,
            setup.FilingNotes,
            setup.SurplusLinesTaxFeeDefinitionId,
            setup.SurplusLinesTaxFeeDefinition?.DisplayName,
            setup.StampingFeeDefinitionId,
            setup.StampingFeeDefinition?.DisplayName,
            setup.FilingFeeDefinitionId,
            setup.FilingFeeDefinition?.DisplayName,
            setup.StatePayeeId,
            setup.StatePayee?.Name,
            setup.FilingPayeeId,
            setup.FilingPayee?.Name,
            setup.CreateFilingPayable,
            setup.FilingPaymentTermsDays,
            setup.FilingFrequency,
            setup.FilingDueDayOfMonth,
            setup.FilingMethod,
            setup.FilingPortalUrl,
            setup.RequiredFilingFormsJson,
            setup.DiligentSearchRequired,
            setup.DiligentSearchNotes,
            setup.AffidavitRequired,
            setup.AffidavitNotes,
            await GetFeeValidationMessagesAsync(setup, ct),
            setup.CreatedAt,
            setup.UpdatedAt,
            setup.CompanyLicenseId,
            setup.CompanyLicense?.HolderName,
            await ResolveTaxPayeeNameAsync(setup, ct));

    // F15: resolve the payee that actually receives the SL tax payable from the linked SL-tax
    // fee's active rule version (the fee engine is the payee SOT). Read-only on the SL screen.
    private async Task<string?> ResolveTaxPayeeNameAsync(SurplusLinesStateSetup setup, CancellationToken ct)
    {
        if (!setup.SurplusLinesTaxFeeDefinitionId.HasValue)
            return null;

        var lob = setup.LineOfBusiness?.ToString();
        var payeeId = await _db.Set<FeeRuleVersion>()
            .Where(v =>
                v.FeeDefinitionId == setup.SurplusLinesTaxFeeDefinitionId.Value &&
                v.EffectiveDate <= setup.EffectiveDate &&
                (!v.DisabledDate.HasValue || v.DisabledDate.Value > setup.EffectiveDate) &&
                (v.ProgramConfigurationId == null || v.ProgramConfigurationId == setup.ProgramConfigurationId) &&
                (v.CarrierId == null || v.CarrierId == setup.CarrierId) &&
                (v.LineOfBusiness == null || v.LineOfBusiness == lob) &&
                (v.StateCode == null || v.StateCode == setup.StateCode) &&
                v.PayableRouting == "Entity" &&
                v.PayablePayeeId != null)
            .OrderByDescending(v => v.EffectiveDate)
            .Select(v => v.PayablePayeeId)
            .FirstOrDefaultAsync(ct);

        if (payeeId is null)
            return null;

        return await _db.Set<Payee>()
            .Where(p => p.Id == payeeId.Value)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<IReadOnlyList<string>> GetFeeValidationMessagesAsync(SurplusLinesStateSetup setup, CancellationToken ct)
    {
        var linkedFees = new (long? Id, string Label, string? DisplayName)[]
        {
            (setup.SurplusLinesTaxFeeDefinitionId, "surplus lines tax", setup.SurplusLinesTaxFeeDefinition?.DisplayName),
            (setup.StampingFeeDefinitionId, "stamping fee", setup.StampingFeeDefinition?.DisplayName),
            (setup.FilingFeeDefinitionId, "filing fee", setup.FilingFeeDefinition?.DisplayName),
        };

        var messages = new List<string>();
        foreach (var linkedFee in linkedFees.Where(f => f.Id.HasValue))
        {
            var hasMatchingRule = await _db.Set<FeeRuleVersion>().AnyAsync(v =>
                v.FeeDefinitionId == linkedFee.Id!.Value &&
                v.EffectiveDate <= setup.EffectiveDate &&
                (!v.DisabledDate.HasValue || v.DisabledDate.Value > setup.EffectiveDate) &&
                (v.ProgramConfigurationId == null || v.ProgramConfigurationId == setup.ProgramConfigurationId) &&
                (v.CarrierId == null || v.CarrierId == setup.CarrierId) &&
                (v.LineOfBusiness == null || v.LineOfBusiness == (setup.LineOfBusiness == null ? null : setup.LineOfBusiness.Value.ToString())) &&
                (v.StateCode == null || v.StateCode == setup.StateCode), ct);

            if (!hasMatchingRule)
            {
                var feeName = linkedFee.DisplayName ?? linkedFee.Label;
                messages.Add($"{feeName} is linked, but no active fee rule matches this setup scope and effective date.");
            }
        }

        return messages;
    }

    private static string GetLobLabel(PolicyLineOfBusiness lob) => lob switch
    {
        PolicyLineOfBusiness.GeneralLiability => "General Liability",
        PolicyLineOfBusiness.InlandMarine => "Inland Marine",
        PolicyLineOfBusiness.AutoLiability => "Auto Liability",
        PolicyLineOfBusiness.AutoPhysicalDamage => "Auto Physical Damage",
        _ => lob.ToString()
    };

    private static string TrimToEmpty(string? value) => value?.Trim() ?? string.Empty;
    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsValidJsonArray(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;

        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string NormalizeJsonArray(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "[]";

        using var document = JsonDocument.Parse(value);
        return JsonSerializer.Serialize(document.RootElement);
    }
}

internal sealed record ResolvedSurplusLinesProgramScope(Guid? ProgramCarrierLobStateId);
