using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.DTOs.Underwriting;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace SIMS.Application.Services;

public class QuoteService : IQuoteService
{
    private readonly IServiceProvider _sp;
    private readonly IWorkflowEngineService _workflowEngine;
    private readonly ICarrierCommissionService _carrierCommissions;
    private readonly IAgentCommissionService _agentCommissions;
    private readonly IQuoteChecklistService _checklist;
    private readonly IPolicyNumberService _policyNumbers;
    private readonly IPolicyTransactionLifecycleService _transactionLifecycle;
    private readonly IPolicyVersionService _policyVersions;
    private readonly IUnderwritingClearanceService _clearance;
    private readonly IUnderwritingReferralService _referrals;
    private readonly IUnderwritingControlEnforcementService _controlEnforcement;

    private Microsoft.EntityFrameworkCore.DbContext Db =>
        (Microsoft.EntityFrameworkCore.DbContext)_sp.GetService(typeof(Microsoft.EntityFrameworkCore.DbContext))!;

    public QuoteService(
        IServiceProvider sp,
        IWorkflowEngineService workflowEngine,
        ICarrierCommissionService carrierCommissions,
        IAgentCommissionService agentCommissions,
        IQuoteChecklistService checklist,
        IPolicyNumberService policyNumbers,
        IPolicyTransactionLifecycleService transactionLifecycle,
        IPolicyVersionService policyVersions,
        IUnderwritingClearanceService clearance,
        IUnderwritingReferralService referrals,
        IUnderwritingControlEnforcementService controlEnforcement)
    {
        _sp = sp;
        _workflowEngine = workflowEngine;
        _carrierCommissions = carrierCommissions;
        _agentCommissions = agentCommissions;
        _checklist = checklist;
        _policyNumbers = policyNumbers;
        _transactionLifecycle = transactionLifecycle;
        _policyVersions = policyVersions;
        _clearance = clearance;
        _referrals = referrals;
        _controlEnforcement = controlEnforcement;
    }

    public async Task<PagedResult<QuoteListItemDto>> GetAllAsync(QueryParameters query, UserAccessScope access)
    {
        var q = Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => !qt.IsDeleted && qt.Submission.EndorsingPolicyId == null)
            .ForAccessScope(access)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.ToLower();
            q = q.Where(qt =>
                qt.QuoteNumber.ToLower().Contains(search) ||
                (qt.PolicyNumber != null && qt.PolicyNumber.ToLower().Contains(search)) ||
                qt.Submission.SubmissionNumber.ToLower().Contains(search) ||
                qt.Carrier.Name.ToLower().Contains(search));
        }

        var total = await q.CountAsync();

        q = query.SortDir.ToLower() == "asc"
            ? q.OrderBy(qt => qt.CreatedAt)
            : q.OrderByDescending(qt => qt.CreatedAt);

        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        return new PagedResult<QuoteListItemDto>
        {
            Items = items.Select(MapToListItemDto),
            TotalCount = total,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }

    public async Task<IEnumerable<QuoteListItemDto>> GetBySubmissionAsync(Guid submissionId, UserAccessScope access)
    {
        var quotes = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.SubmissionId == submissionId && !qt.IsDeleted)
            .ForAccessScope(access)
            .OrderByDescending(qt => qt.CreatedAt)
            .ToListAsync();

        var dtos = quotes.Select(MapToListItemDto).ToList();
        await PopulateBoundPolicyIdsAsync(dtos);
        return dtos;
    }

    public async Task<IEnumerable<QuoteListItemDto>> GetBoundByInsuredAsync(Guid insuredId)
    {
        var quotes = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Submission.InsuredId == insuredId && qt.Status == QuoteStatus.Bound && !qt.IsDeleted && qt.Submission.EndorsingPolicyId == null)
            .OrderByDescending(qt => qt.BoundDate)
            .ToListAsync();

        var dtos = quotes.Select(MapToListItemDto).ToList();
        await PopulateBoundPolicyIdsAsync(dtos);
        return dtos;
    }

    public async Task<Result<QuoteDto>> GetByIdAsync(Guid id, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        return quote == null
            ? Result<QuoteDto>.Failure("NOT_FOUND", "Quote not found.")
            : Result<QuoteDto>.Success(await MapToDtoWithPolicyAsync(quote));
    }

    public async Task<Result<QuoteDto>> CreateAsync(QuoteCreateDto dto, Guid createdById, UserAccessScope? access = null)
    {
        var validation = ValidateQuoteCreateOrUpdate(dto);
        if (validation is not null)
            return Result<QuoteDto>.Failure(validation.Value.Code, validation.Value.Message);

        var submissionQuery = Db.Set<Submission>()
            .Include(s => s.Insured)
            .Where(s => s.Id == dto.SubmissionId && !s.IsDeleted);

        if (access.HasValue)
            submissionQuery = submissionQuery.ForAccessScope(access.Value);

        var submission = await submissionQuery.FirstOrDefaultAsync();
        if (submission == null)
            return access.HasValue
                ? Result<QuoteDto>.Failure(BusinessDataAccess.AccessDeniedCode, BusinessDataAccess.AccessDeniedMessage)
                : Result<QuoteDto>.Failure("INVALID_SUBMISSION", "Submission not found.");

        var carrierId = dto.CarrierId;
        var lineOfBusiness = dto.LineOfBusiness;
        if (!dto.ProgramId.HasValue)
            return Result<QuoteDto>.Failure("PROGRAM_REQUIRED", "A program is required to create a quote.");
        var program = await Db.Set<ProgramConfiguration>()
            .FirstOrDefaultAsync(p => p.Id == dto.ProgramId.Value && !p.IsDeleted && p.IsActive);
        if (program == null)
            return Result<QuoteDto>.Failure("INVALID_PROGRAM", "Program not found or inactive.");

        var carrier = await Db.Set<Carrier>()
            .FirstOrDefaultAsync(c => c.Id == carrierId && !c.IsDeleted && c.IsActive);
        if (carrier == null)
            return Result<QuoteDto>.Failure("INVALID_CARRIER", "Carrier not found or inactive.");

        var programPathValidation = await ValidateProgramSetupPathAsync(program, carrierId, lineOfBusiness, submission, dto.EffectiveDate);
        if (programPathValidation is not null)
            return Result<QuoteDto>.Failure(programPathValidation.Value.Code, programPathValidation.Value.Message);

        // Look up commission rates from setup tables
        var asOfDate = dto.EffectiveDate;
        var lobKey = lineOfBusiness.ToString();

        var carrierRates = await _carrierCommissions.GetActiveRatesAsync(carrierId, lobKey, asOfDate, program?.Id);
        var agentRate = submission.AgentId.HasValue
            ? await _agentCommissions.GetActiveRateAsync(submission.AgentId.Value, lobKey, asOfDate, program?.Id, carrierId, submission.Insured?.State)
            : null;

        var quoteNumber = await GenerateQuoteNumberAsync();
        var total = dto.PremiumAmount + dto.TaxesAndFees;

        // W17: the state's surplus-lines setup decides whether this is a filing-state quote.
        var slSetup = await SurplusLinesComplianceGuard.ResolveSetupAsync(
            Db, submission.Insured?.State, program?.Id, carrierId, lineOfBusiness, dto.EffectiveDate);

        var quote = new Quote
        {
            QuoteNumber = quoteNumber,
            SubmissionId = dto.SubmissionId,
            ProgramId = program?.Id,
            Program = program,
            CarrierId = carrierId,
            LineOfBusiness = lineOfBusiness,
            EffectiveDate = dto.EffectiveDate,
            ExpirationDate = dto.ExpirationDate,
            PremiumAmount = dto.PremiumAmount,
            TaxesAndFees = dto.TaxesAndFees,
            TotalPremium = total,
            CarrierCommissionRate = carrierRates?.CommissionRate ?? 0,
            SMMRetentionRate = carrierRates?.SMMRetentionRate ?? 0,
            AgentCommissionRate = agentRate ?? 0,
            CompanyId = dto.CompanyId,
            ProducerId = dto.ProducerId ?? submission.ProducerId,
            IsFilingState = slSetup?.FilingRequired ?? dto.IsFilingState,
            CoverageDescription = dto.CoverageDescription,
            Deductible = dto.Deductible,
            Limit = dto.Limit,
            UninsuredMotoristLimit = dto.UninsuredMotoristLimit,
            MedicalPaymentsLimit = dto.MedicalPaymentsLimit,
            CreatedById = createdById
        };

        Db.Set<Quote>().Add(quote);
        await Db.SaveChangesAsync();

        await _checklist.SeedDefaultsAsync(quote.Id, quote.LineOfBusiness);

        await Db.Entry(quote).Reference(qt => qt.Submission).LoadAsync();
        await Db.Entry(quote).Reference(qt => qt.Program).LoadAsync();
        await Db.Entry(quote).Reference(qt => qt.Carrier).LoadAsync();

        await _workflowEngine.FireEventAsync(
            "quote.created",
            TaskEntityType.Quote,
            quote.Id,
            BuildQuoteContext(quote));

        return Result<QuoteDto>.Success(MapToDto(quote));
    }

    public async Task<Result<QuoteDto>> UpdateAsync(Guid id, QuoteUpdateDto dto, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (quote == null) return Result<QuoteDto>.Failure("NOT_FOUND", "Quote not found.");
        if (quote.Status == QuoteStatus.Bound)
            return Result<QuoteDto>.Failure("ALREADY_BOUND", "Cannot edit a bound policy.");
        var validation = ValidateQuoteCreateOrUpdate(dto);
        if (validation is not null)
            return Result<QuoteDto>.Failure(validation.Value.Code, validation.Value.Message);

        var carrierId = dto.CarrierId;
        var lineOfBusiness = dto.LineOfBusiness;
        if (!dto.ProgramId.HasValue)
            return Result<QuoteDto>.Failure("PROGRAM_REQUIRED", "A program is required for a quote.");
        var program = await Db.Set<ProgramConfiguration>()
            .FirstOrDefaultAsync(p => p.Id == dto.ProgramId.Value && !p.IsDeleted && p.IsActive);
        if (program == null)
            return Result<QuoteDto>.Failure("INVALID_PROGRAM", "Program not found or inactive.");

        var carrier = await Db.Set<Carrier>()
            .FirstOrDefaultAsync(c => c.Id == carrierId && !c.IsDeleted && c.IsActive);
        if (carrier == null)
            return Result<QuoteDto>.Failure("INVALID_CARRIER", "Carrier not found or inactive.");

        var programPathValidation = await ValidateProgramSetupPathAsync(program, carrierId, lineOfBusiness, quote.Submission, dto.EffectiveDate);
        if (programPathValidation is not null)
            return Result<QuoteDto>.Failure(programPathValidation.Value.Code, programPathValidation.Value.Message);

        var previousStatus = quote.Status;
        var lobChanged = quote.CarrierId != carrierId || quote.LineOfBusiness != lineOfBusiness || quote.ProgramId != program?.Id;

        quote.ProgramId = program?.Id;
        quote.Program = program;
        quote.CarrierId = carrierId;
        quote.LineOfBusiness = lineOfBusiness;
        quote.EffectiveDate = dto.EffectiveDate;
        quote.ExpirationDate = dto.ExpirationDate;
        quote.PremiumAmount = dto.PremiumAmount;
        quote.TaxesAndFees = dto.TaxesAndFees;
        quote.TotalPremium = dto.PremiumAmount + dto.TaxesAndFees;
        var slSetup = await SurplusLinesComplianceGuard.ResolveSetupAsync(
            Db, quote.Submission?.Insured?.State, program.Id, carrierId, lineOfBusiness, dto.EffectiveDate);
        quote.IsFilingState = slSetup?.FilingRequired ?? dto.IsFilingState;
        quote.CoverageDescription = dto.CoverageDescription;
        quote.Deductible = dto.Deductible;
        quote.Limit = dto.Limit;
        quote.UninsuredMotoristLimit = dto.UninsuredMotoristLimit;
        quote.MedicalPaymentsLimit = dto.MedicalPaymentsLimit;
        quote.Status = dto.Status;
        quote.UpdatedAt = DateTime.UtcNow;

        // Re-look up commission rates if carrier or LOB changed
        if (lobChanged)
        {
            var lobKey = lineOfBusiness.ToString();
            var asOfDate = dto.EffectiveDate;
            var carrierRates = await _carrierCommissions.GetActiveRatesAsync(carrierId, lobKey, asOfDate, program?.Id);
            quote.CarrierCommissionRate = carrierRates?.CommissionRate ?? 0;
            quote.SMMRetentionRate = carrierRates?.SMMRetentionRate ?? 0;

            var submission = await Db.Set<Submission>().FirstOrDefaultAsync(s => s.Id == quote.SubmissionId);
            if (submission?.AgentId.HasValue == true)
            {
                var insured = await Db.Entry(submission).Reference(s => s.Insured).Query().FirstOrDefaultAsync();
                var agentRate = await _agentCommissions.GetActiveRateAsync(submission.AgentId.Value, lobKey, asOfDate, program?.Id, carrierId, insured?.State);
                quote.AgentCommissionRate = agentRate ?? 0;
            }
        }

        await Db.SaveChangesAsync();

        await Db.Entry(quote).Reference(qt => qt.Program).LoadAsync();
        await Db.Entry(quote).Reference(qt => qt.Carrier).LoadAsync();

        if (dto.Status != previousStatus)
        {
            var eventName = dto.Status switch
            {
                QuoteStatus.Submitted => "quote.status.submitted",
                QuoteStatus.Quoted    => "quote.status.quoted",
                QuoteStatus.Declined  => "quote.status.declined",
                QuoteStatus.Cancelled => "quote.status.cancelled",
                QuoteStatus.Expired   => "quote.status.expired",
                _                     => null
            };

            if (eventName != null)
                await _workflowEngine.FireEventAsync(
                    eventName,
                    TaskEntityType.Quote,
                    quote.Id,
                    BuildQuoteContext(quote));
        }

        return Result<QuoteDto>.Success(MapToDto(quote));
    }

    public async Task<Result<QuoteDto>> SetStatusAsync(Guid id, QuoteStatus newStatus, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (quote == null) return Result<QuoteDto>.Failure("NOT_FOUND", "Quote not found.");
        if (quote.Status == QuoteStatus.Bound)
            return Result<QuoteDto>.Failure("ALREADY_BOUND", "Cannot change the status of a bound quote.");

        // Whitelisted transitions. Never transition TO Bound (bind endpoint only) or TO Cancelled (a policy concept).
        var allowed = quote.Status switch
        {
            QuoteStatus.Draft     => newStatus is QuoteStatus.Submitted or QuoteStatus.Quoted or QuoteStatus.Declined,
            QuoteStatus.Submitted => newStatus is QuoteStatus.Quoted or QuoteStatus.Declined or QuoteStatus.Draft,
            QuoteStatus.Quoted    => newStatus is QuoteStatus.Declined or QuoteStatus.Draft,
            QuoteStatus.Declined  => newStatus is QuoteStatus.Draft,
            QuoteStatus.Expired   => newStatus is QuoteStatus.Draft,
            _                     => false,
        };
        if (!allowed)
            return Result<QuoteDto>.Failure("INVALID_TRANSITION", $"Cannot change quote status from {quote.Status} to {newStatus}.");

        var previousStatus = quote.Status;
        quote.Status = newStatus;
        quote.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();

        var eventName = newStatus switch
        {
            QuoteStatus.Submitted => "quote.status.submitted",
            QuoteStatus.Quoted    => "quote.status.quoted",
            QuoteStatus.Declined  => "quote.status.declined",
            QuoteStatus.Expired   => "quote.status.expired",
            _                     => null
        };
        if (eventName != null && newStatus != previousStatus)
            await _workflowEngine.FireEventAsync(
                eventName,
                TaskEntityType.Quote,
                quote.Id,
                BuildQuoteContext(quote));

        return Result<QuoteDto>.Success(await MapToDtoWithPolicyAsync(quote));
    }

    public async Task<Result<QuoteDto>> BindAsync(Guid id, QuoteBindDto dto, UserAccessScope access, IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Submission).ThenInclude(s => s.Locations)
            .Include(qt => qt.Submission).ThenInclude(s => s.Vehicles)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (quote == null) return Result<QuoteDto>.Failure("NOT_FOUND", "Quote not found.");
        if (quote.Status == QuoteStatus.Bound)
            return Result<QuoteDto>.Failure("ALREADY_BOUND", "Quote is already bound.");
        if (quote.Status is not (QuoteStatus.Draft or QuoteStatus.Submitted or QuoteStatus.Quoted))
            return Result<QuoteDto>.Failure("QUOTE_NOT_BINDABLE", $"A quote with status {quote.Status} cannot be bound.");
        var amountValidation = ValidateQuoteAmounts(quote.PremiumAmount, quote.TaxesAndFees);
        if (amountValidation is not null)
            return Result<QuoteDto>.Failure(amountValidation.Value.Code, amountValidation.Value.Message);
        var dateValidation = ValidateBindDates(dto);
        if (dateValidation is not null)
            return Result<QuoteDto>.Failure(dateValidation.Value.Code, dateValidation.Value.Message);

        // Fail-closed identity/path/re-rate guards (WS5-R Batch 1, A1.4/A1.5).
        if (quote.Submission == null)
            return Result<QuoteDto>.Failure("NOT_FOUND", "Quote submission not found.");
        if (quote.Submission.EndorsingPolicyId != null)
            return Result<QuoteDto>.Failure("ENDORSEMENT_DRAFT_NOT_BINDABLE", "This quote is an endorsement draft. Issue it from the policy's endorsement instead of binding it.");
        if (quote.ProgramId == null)
            return Result<QuoteDto>.Failure("PROGRAM_REQUIRED", "A program is required to bind this quote.");

        var submissionLobs = ParseLinesOfBusiness(quote.Submission.LinesOfBusiness);
        if (submissionLobs.Count > 0 && !submissionLobs.Contains(quote.LineOfBusiness))
            return Result<QuoteDto>.Failure("QUOTE_LOB_NOT_IN_SUBMISSION", $"{quote.LineOfBusiness} is not one of the submission's declared lines of business.");

        var hasRatingSnapshot = await Db.Set<QuoteRatingSnapshot>().AnyAsync(s => s.QuoteId == quote.Id && !s.IsDeleted);
        if (hasRatingSnapshot && dto.EffectiveDate != quote.EffectiveDate)
            return Result<QuoteDto>.Failure("RERATE_REQUIRED", "The effective date changed since this quote was rated. Re-rate the quote at the new effective date before binding.");

        var bindPathValidation = await ValidateProgramSetupPathAsync(quote.Program, quote.CarrierId, quote.LineOfBusiness, quote.Submission, dto.EffectiveDate);
        if (bindPathValidation is not null)
            return Result<QuoteDto>.Failure(bindPathValidation.Value.Code, bindPathValidation.Value.Message);

        // Seed the form list if the Forms tab was never opened, and re-check conditional forms against
        // the coverages and interests as they stand at bind.
        var formSelection = (IQuotePolicyFormSelectionService?)_sp.GetService(typeof(IQuotePolicyFormSelectionService));
        if (formSelection != null)
            await formSelection.GetOrSeedAsync(quote.Id);
        if (!await HasIncludedPolicyFormsAsync(quote.Id))
            return Result<QuoteDto>.Failure("POLICY_FORMS_REQUIRED", "Select the policy forms for this quote before binding.");
        var clearance = await _clearance.EvaluateSubmissionAsync(quote.SubmissionId, access.UserId);
        if (clearance.OverallStatus == UnderwritingClearanceStatus.Blocked)
            return Result<QuoteDto>.Failure("CLEARANCE_BLOCKED", "Resolve blocked underwriting clearance results before binding this quote.");
        if (await _referrals.HasOpenRequiredReferralsAsync(quote.SubmissionId))
            return Result<QuoteDto>.Failure("REFERRAL_REQUIRED", "Resolve required underwriting referrals before binding this quote.");
        var controlSummary = await _controlEnforcement.EvaluateQuoteAsync(quote.Id, UnderwritingControlStage.Bind, access.UserId);
        if (controlSummary.HasBlockingResults)
            return Result<QuoteDto>.Failure("UNDERWRITING_CONTROL_BLOCKED", BuildControlBlockMessage("binding", controlSummary.BlockingResults));

        // Bind integrity (WS13/13a): licensing hard-blocks; open Bind-stage checklist items and
        // Required subjectivities block unless an authority approval lets the quote bind subject to them.
        var bindRequirements = (IBindRequirementsService?)_sp.GetService(typeof(IBindRequirementsService));
        if (bindRequirements != null)
        {
            var requirementsGate = await EnsureBindRequirementsAsync(bindRequirements, quote, dto, access.UserId, currentUserPermissions ?? Array.Empty<string>());
            if (requirementsGate is not null)
                return Result<QuoteDto>.Failure(requirementsGate.Value.Code, requirementsGate.Value.Message);
        }

        // Commission fail-closed (WS5-R Batch 1, A1.1). Absence of a schedule blocks the bind;
        // a deliberate 0%-rate schedule row is the supported path for concede-commission accounts.
        // Re-resolve at the bind effective date and refresh the stored rates so the bound policy
        // reflects current schedule values (not a possibly-stale create-time 0% default).
        var commissionLobKey = quote.LineOfBusiness.ToString();
        var boundCarrierRates = await _carrierCommissions.GetActiveRatesAsync(quote.CarrierId, commissionLobKey, dto.EffectiveDate, quote.ProgramId);
        if (boundCarrierRates == null)
            return Result<QuoteDto>.Failure("COMMISSION_SCHEDULE_MISSING", "No carrier commission schedule is configured for this carrier, line of business, and program. Add a schedule (a deliberate 0% row is allowed) before binding.");
        decimal? boundAgentRate = null;
        if (quote.Submission.AgentId is Guid boundAgentId)
        {
            boundAgentRate = await _agentCommissions.GetActiveRateAsync(boundAgentId, commissionLobKey, dto.EffectiveDate, quote.ProgramId, quote.CarrierId, quote.Submission.Insured?.State);
            if (boundAgentRate == null)
                return Result<QuoteDto>.Failure("COMMISSION_SCHEDULE_MISSING", "No agent commission schedule is configured for this agent, line of business, and program. Add a schedule (a deliberate 0% row is allowed) before binding.");
        }
        quote.CarrierCommissionRate = boundCarrierRates.CommissionRate;
        quote.SMMRetentionRate = boundCarrierRates.SMMRetentionRate;
        if (boundAgentRate.HasValue)
            quote.AgentCommissionRate = boundAgentRate.Value;

        // Surplus lines fail-closed (WS12): no bind without an active SL setup for the home state,
        // and in a filing state the license, SL tax and stamping must be in place and actually
        // charged. The setup, not the quote checkbox, decides the filing flag (W17).
        var feeCalculation = (IFeeCalculationService?)_sp.GetService(typeof(IFeeCalculationService)) ?? new FeeCalculationService(_sp);
        var surplusLines = await SurplusLinesComplianceGuard.EvaluateAsync(Db, feeCalculation, new SurplusLinesGuardContext(
            HomeState: quote.Submission.Insured?.State,
            ProgramId: quote.ProgramId,
            CarrierId: quote.CarrierId,
            LineOfBusiness: quote.LineOfBusiness,
            AsOf: dto.EffectiveDate,
            GrossPremium: quote.PremiumAmount,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LocationCount: quote.Submission.Locations?.Count(l => !l.IsDeleted) ?? 1,
            VehicleCount: quote.Submission.Vehicles?.Count(v => !v.IsDeleted) ?? 1), "binding");
        if (!surplusLines.IsSuccess)
            return Result<QuoteDto>.Failure(surplusLines.ErrorCode!, surplusLines.ErrorMessage!);
        quote.IsFilingState = surplusLines.Value!.FilingRequired;

        await using var dbTransaction = await Db.Database.BeginTransactionAsync();

        var policyNumberResult = await _policyNumbers.GenerateForBindAsync(quote, access.UserId, dto.EffectiveDate);
        if (!policyNumberResult.IsSuccess || policyNumberResult.Value == null)
            return Result<QuoteDto>.Failure(policyNumberResult.ErrorCode ?? "POLICY_NUMBER_ERROR", policyNumberResult.ErrorMessage ?? "Policy number could not be assigned.");
        var policyNumber = policyNumberResult.Value;

        quote.Status = QuoteStatus.Bound;
        quote.PolicyNumber = policyNumber.PolicyNumber;
        quote.BoundDate = dto.BoundDate;
        quote.EffectiveDate = dto.EffectiveDate;
        quote.ExpirationDate = dto.ExpirationDate;
        quote.UpdatedAt = DateTime.UtcNow;

        // Lock the latest rating snapshot, if one exists. Once locked, the rating
        // engine won't replace it, the UI shows it as read-only, and any future
        // re-rating produces a NEW snapshot rather than mutating this one.
        var latestSnapshot = await Db.Set<QuoteRatingSnapshot>()
            .Where(s => s.QuoteId == quote.Id && !s.IsDeleted)
            .OrderByDescending(s => s.RatedAt)
            .FirstOrDefaultAsync();
        if (latestSnapshot != null)
        {
            latestSnapshot.IsBoundSnapshot = true;
            latestSnapshot.UpdatedAt = DateTime.UtcNow;
        }

        // Create the Policy record
        var policy = new Policy
        {
            PolicyNumber = policyNumber.PolicyNumber,
            BasePolicyNumber = policyNumber.BasePolicyNumber,
            PolicyTermNumber = policyNumber.TermNumber,
            PolicyNumberSequenceId = policyNumber.SequenceId,
            PolicyNumberAssignmentId = policyNumber.AssignmentId,
            SubmissionId = quote.SubmissionId,
            BoundQuoteId = quote.Id,
            ProgramId = quote.ProgramId,
            CarrierId = quote.CarrierId,
            LineOfBusiness = quote.LineOfBusiness,
            EffectiveDate = dto.EffectiveDate,
            ExpirationDate = dto.ExpirationDate,
            PremiumAmount = quote.PremiumAmount,
            TaxesAndFees = quote.TaxesAndFees,
            TotalPremium = quote.TotalPremium,
            Status = PolicyStatus.Active,
            BoundDate = dto.BoundDate,
        };
        Db.Set<Policy>().Add(policy);

        // Update submission status if all quotes are now bound
        var submission = quote.Submission;
        var otherQuotes = await Db.Set<Quote>()
            .Where(qt => qt.SubmissionId == quote.SubmissionId && !qt.IsDeleted && qt.Id != id)
            .ToListAsync();
        if (submission != null && otherQuotes.All(qt => qt.Status == QuoteStatus.Bound))
            submission.Status = SubmissionStatus.Bound;

        await Db.SaveChangesAsync();

        if (policyNumber.SequenceId.HasValue)
        {
            var usage = await Db.Set<PolicyNumberSequenceUsage>()
                .FirstOrDefaultAsync(u => u.QuoteId == quote.Id && u.FullPolicyNumber == policy.PolicyNumber);
            if (usage != null)
            {
                usage.PolicyId = policy.Id;
                await Db.SaveChangesAsync();
            }
        }

        // NewBusiness transaction
        var txnNumber = await GenerateTransactionNumberAsync();
        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            TransactionType = TransactionType.NewBusiness,
            Status = PolicyTransactionStatus.Issued,
            TransactionNumber = txnNumber,
            EffectiveDate = dto.EffectiveDate,
            ExpirationDate = dto.ExpirationDate,
            SourceQuoteId = quote.Id,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            IssuedById = access.UserId,
            IssuedAt = DateTime.UtcNow,
            PremiumBefore = 0m,
            PremiumChange = quote.TotalPremium,
            NewTotalPremium = quote.TotalPremium,
            PremiumAfter = quote.TotalPremium,
            TaxesAndFeesDelta = quote.TaxesAndFees,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
        };
        Db.Set<PolicyTransaction>().Add(transaction);
        await Db.SaveChangesAsync();
        var policyVersion = await _policyVersions.CreateVersionAsync(policy, transaction, null, access.UserId);
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "New business transaction created during quote bind.");

        // Auto-create invoice
        var invoicing = (IInvoicingService)_sp.GetService(typeof(IInvoicingService))!;
        var invoiceReq = new CreateInvoiceRequest(
            EffectiveDate: dto.EffectiveDate,
            GrossPremium: quote.PremiumAmount,
            StateCode: quote.Submission?.Insured?.State ?? "",
            IsEndorsement: false,
            IsFilingState: quote.IsFilingState,
            CarrierId: quote.CarrierId,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LineOfBusiness: quote.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: quote.Submission?.Locations?.Count(l => !l.IsDeleted) ?? 1,
            VehicleCount: quote.Submission?.Vehicles?.Count(v => !v.IsDeleted) ?? 1,
            PolicyTransactionId: transaction.Id,
            PolicyVersionId: policyVersion.Id,
            ProgramConfigurationId: quote.ProgramId
        );
        var invoiceResult = await invoicing.BindAsync(invoiceReq, access.UserId);
        if (!invoiceResult.IsSuccess)
            return Result<QuoteDto>.Failure(invoiceResult.ErrorCode ?? "INVOICE_FAILED", invoiceResult.ErrorMessage ?? "Invoice could not be created.");

        // Surplus-lines compliance follow-ups: if the policy's state setup requires diligent
        // search and/or an affidavit, queue post-bind tasks (assigned like other bind tasks).
        await CreateSurplusLinesComplianceTasksAsync(quote, policy, transaction, dto.EffectiveDate);

        // Subjectivities still open at bind get a due date and a follow-up task (WS13a).
        var openSubjectivities = 0;
        DateOnly? subjectivitiesDue = null;
        if (bindRequirements != null)
        {
            (openSubjectivities, subjectivitiesDue) = await bindRequirements.StampOpenSubjectivitiesAtBindAsync(quote.Id, dto.BoundDate);
            if (openSubjectivities > 0)
            {
                await AddSurplusLinesTaskAsync(SubjectivityTaskTypeName,
                    $"Clear the {openSubjectivities} open subjectivit{(openSubjectivities == 1 ? "y" : "ies")} on this policy (due {subjectivitiesDue:MM/dd/yyyy}).",
                    quote, policy, transaction,
                    subjectivitiesDue?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
                await Db.SaveChangesAsync();
            }
        }

        await dbTransaction.CommitAsync();

        await _workflowEngine.FireEventAsync(
            "quote.status.bound",
            TaskEntityType.Quote,
            quote.Id,
            BuildQuoteContext(quote));

        if (openSubjectivities > 0)
        {
            // Notices: attach a workflow email rule (Doc Library email template) to this event to
            // tell the agent what is outstanding, and/or remind them at SubjectivitiesDueDate-7d.
            await _workflowEngine.FireEventAsync(
                WorkflowEventCatalog.SubjectivitiesOpen,
                TaskEntityType.PolicyTransaction,
                transaction.Id,
                new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["PolicyTransactionId"] = transaction.Id,
                    ["PolicyId"] = policy.Id,
                    ["TransactionType"] = transaction.TransactionType.ToString(),
                    ["Status"] = transaction.Status.ToString(),
                    ["EffectiveDate"] = transaction.EffectiveDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                    ["OpenSubjectivityCount"] = openSubjectivities,
                    ["SubjectivitiesDueDate"] = (subjectivitiesDue ?? dto.BoundDate).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                });
        }

        var dtoResult = MapToDto(quote);
        dtoResult.BoundPolicyId = policy.Id;
        return Result<QuoteDto>.Success(dtoResult);
    }

    private const string SubjectivityTaskTypeName = "Subjectivities - Follow Up";

    private async Task<(string Code, string Message)?> EnsureBindRequirementsAsync(
        IBindRequirementsService bindRequirements,
        Quote quote,
        QuoteBindDto dto,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var evaluation = await bindRequirements.EvaluateAsync(quote.Id, dto.BoundDate);
        if (evaluation.Issues.Count == 0)
            return null;

        var hardBlocks = evaluation.Issues.Where(i => !i.CanBindSubjectTo).ToList();
        if (hardBlocks.Count > 0)
            return (hardBlocks[0].Code, string.Join(" ", hardBlocks.Select(i => i.Message)));

        var open = evaluation.Issues;
        var labels = open.Take(3).Select(i => i.Label);
        var suffix = open.Count > 3 ? $" and {open.Count - 3} more" : "";
        var list = $"{string.Join(", ", labels)}{suffix}";
        if (!dto.BindSubjectToOpenRequirements)
            return ("BIND_REQUIREMENTS_INCOMPLETE", $"Complete these before binding: {list}. To bind subject to them, choose \"Bind subject to open items\" (needs underwriting authority).");

        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return ("BIND_REQUIREMENTS_INCOMPLETE", $"Complete these before binding: {list}.");

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Quote,
                quote.Id,
                "quote.bind.subject-to-open-requirements",
                "Bind subject to open requirements",
                AppPermissions.UnderwritingAuthorityApprove,
                "BindSubjectTo",
                $"Bind with open items: {list}.",
                JsonSerializer.Serialize(new { QuoteId = quote.Id, quote.QuoteNumber, OpenItems = open.Select(i => new { i.Kind, i.Label }) }),
                null),
            currentUserPermissions,
            currentUserId);
        return authority.Allowed ? null : ("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private const string SlDiligentSearchTaskTypeName = "Surplus Lines - Diligent Search";
    private const string SlAffidavitTaskTypeName = "Surplus Lines - Affidavit";

    // Post-bind compliance tasks driven by the resolved SurplusLinesStateSetup flags.
    private async Task CreateSurplusLinesComplianceTasksAsync(Quote quote, Policy policy, PolicyTransaction transaction, DateOnly asOf)
    {
        var state = quote.Submission?.Insured?.State;
        if (string.IsNullOrWhiteSpace(state))
            return;

        var candidates = await Db.Set<SurplusLinesStateSetup>()
            .Where(s => s.IsActive)
            .ToListAsync();
        var setup = SurplusLinesSetupResolver.Resolve(
            candidates, state, quote.ProgramId, quote.CarrierId, quote.LineOfBusiness, asOf);
        if (setup == null)
            return;

        var created = false;
        if (setup.DiligentSearchRequired)
        {
            await AddSurplusLinesTaskAsync(SlDiligentSearchTaskTypeName,
                "Complete and file the diligent-search / effort documentation for this surplus-lines policy.",
                quote, policy, transaction);
            created = true;
        }
        if (setup.AffidavitRequired)
        {
            await AddSurplusLinesTaskAsync(SlAffidavitTaskTypeName,
                "Complete and file the surplus-lines affidavit for this policy.",
                quote, policy, transaction);
            created = true;
        }

        if (created)
            await Db.SaveChangesAsync();
    }

    private async Task AddSurplusLinesTaskAsync(string taskTypeName, string description, Quote quote, Policy policy, PolicyTransaction transaction, DateTime? dueDate = null)
    {
        var taskType = await Db.Set<TaskType>()
            .FirstOrDefaultAsync(t => t.Name == taskTypeName && !t.IsDeleted);
        if (taskType == null)
        {
            taskType = new TaskType
            {
                Name = taskTypeName,
                Description = description,
                DefaultPriority = TaskPriority.Medium,
                AssignedRoleTemplate = "AssistantUW",
                DueDateFormula = "P1D",
                IsActive = true,
            };
            Db.Set<TaskType>().Add(taskType);
        }
        else if (!taskType.IsActive)
        {
            taskType.IsActive = true;
            taskType.UpdatedAt = DateTime.UtcNow;
        }

        var assistantUwId = quote.Submission?.AssistantUWId;
        Db.Set<TaskInstance>().Add(new TaskInstance
        {
            TaskType = taskType,
            EntityType = TaskEntityType.PolicyTransaction,
            EntityId = transaction.Id,
            AssignedUserId = assistantUwId,
            AssignedRoleExpression = assistantUwId.HasValue ? null : "AssistantUW",
            Status = TaskInstanceStatus.Open,
            Priority = taskType.DefaultPriority,
            DueDate = dueDate ?? DateTime.UtcNow.AddDays(1),
            ReferenceUrl = $"/policies/{policy.Id}",
        });
    }

    public async Task<Result<InvoicePreviewDto>> GetInvoicePreviewAsync(Guid id, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission).ThenInclude(s => s.Insured)
            .Include(qt => qt.Submission).ThenInclude(s => s.Locations)
            .Include(qt => qt.Submission).ThenInclude(s => s.Vehicles)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        if (quote == null)
            return Result<InvoicePreviewDto>.Failure("NOT_FOUND", "Quote not found.");

        var feeCalc = (IFeeCalculationService)_sp.GetService(typeof(IFeeCalculationService))!;
        var ctx = new PolicyContext(
            EffectiveDate: quote.EffectiveDate,
            GrossPremium: quote.PremiumAmount,
            StateCode: quote.Submission?.Insured?.State ?? "",
            IsEndorsement: false,
            IsFilingState: quote.IsFilingState,
            CarrierId: quote.CarrierId,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LineOfBusiness: quote.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: quote.Submission?.Locations?.Count(l => !l.IsDeleted) ?? 1,
            VehicleCount: quote.Submission?.Vehicles?.Count(v => !v.IsDeleted) ?? 1,
            ProgramConfigurationId: quote.ProgramId);

        var calcResult = await feeCalc.CalculateAsync(ctx);
        var lines = calcResult.Lines
            .Select(l => new InvoiceLineDto(
                Id: 0,
                FeeCode: l.FeeCode,
                FeeDisplayName: l.FeeDisplayName,
                FeeCategory: l.FeeCategory,
                Amount: l.Amount,
                IsTaxable: l.IsTaxable,
                AccountCode: "",
                AccountLabel: ""))
            .ToList();

        var totalFees = lines.Sum(l => l.Amount);
        return Result<InvoicePreviewDto>.Success(new InvoicePreviewDto(
            GrossPremium: quote.PremiumAmount,
            TotalFees: totalFees,
            TotalAmount: quote.PremiumAmount + totalFees,
            Lines: lines));
    }

    public async Task<Result<QuoteDto>> ApplyCommissionOverrideAsync(
        Guid id, CommissionOverrideRequest req, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Include(qt => qt.Submission)
            .Include(qt => qt.Program)
            .Include(qt => qt.Carrier)
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (quote == null) return Result<QuoteDto>.Failure("NOT_FOUND", "Quote not found.");
        if (quote.Status == QuoteStatus.Bound)
            return Result<QuoteDto>.Failure("ALREADY_BOUND", "Cannot modify commission on a bound policy.");

        if (req.GivebackAmount == null && req.NewAgentRate == null)
            return Result<QuoteDto>.Failure("INVALID_REQUEST", "Provide either a giveback amount or a new agent rate.");
        if (req.GivebackAmount != null && req.NewAgentRate != null)
            return Result<QuoteDto>.Failure("INVALID_REQUEST", "Provide either a giveback amount or a new agent rate, not both.");

        var oldPremium = quote.PremiumAmount;
        var oldAgentDollars = Math.Round(oldPremium * quote.AgentCommissionRate, 4);
        var oldCarrierDollars = Math.Round(oldPremium * quote.CarrierCommissionRate, 4);
        var oldSMMDollars = Math.Round(oldPremium * quote.SMMRetentionRate, 4);

        decimal givebackAmount;
        if (req.GivebackAmount.HasValue)
        {
            givebackAmount = req.GivebackAmount.Value;
        }
        else
        {
            // Apply new rate to old premium to determine new agent dollar amount
            var newAgentDollars = Math.Round(oldPremium * req.NewAgentRate!.Value, 4);
            givebackAmount = oldAgentDollars - newAgentDollars;
        }

        if (givebackAmount <= 0)
            return Result<QuoteDto>.Failure("INVALID_GIVEBACK", "Giveback amount must reduce the agent commission.");
        if (givebackAmount >= oldAgentDollars)
            return Result<QuoteDto>.Failure("INVALID_GIVEBACK", "Giveback amount cannot exceed the agent's full commission.");

        var newPremium = oldPremium - givebackAmount;
        if (newPremium <= 0)
            return Result<QuoteDto>.Failure("INVALID_GIVEBACK", "Resulting premium would be zero or negative.");

        // Recalculate all rates on the new premium (dollar amounts for carrier + SMM unchanged)
        var newCarrierRate = newPremium > 0 ? Math.Round(oldCarrierDollars / newPremium, 6) : 0;
        var newSMMRate = newPremium > 0 ? Math.Round(oldSMMDollars / newPremium, 6) : 0;
        var newAgentRate = newPremium > 0 ? Math.Round((oldAgentDollars - givebackAmount) / newPremium, 6) : 0;

        // Update premium on the quote
        quote.PremiumAmount = Math.Round(newPremium, 2);
        quote.TotalPremium = Math.Round(newPremium + quote.TaxesAndFees, 2);

        // Lock the override rates
        quote.CommissionOverrideCarrierRate = newCarrierRate;
        quote.CommissionOverrideSMMRate = newSMMRate;
        quote.CommissionOverrideAgentRate = newAgentRate;
        quote.CommissionOverrideBy = access.UserId;
        quote.CommissionOverrideAt = DateTime.UtcNow;
        quote.UpdatedAt = DateTime.UtcNow;

        await Db.SaveChangesAsync();

        return Result<QuoteDto>.Success(MapToDto(quote));
    }

    public async Task<Result> DeleteAsync(Guid id, UserAccessScope access)
    {
        var quote = await Db.Set<Quote>()
            .Where(qt => qt.Id == id && !qt.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (quote == null) return Result.Failure("NOT_FOUND", "Quote not found.");
        if (quote.Status == QuoteStatus.Bound)
            return Result.Failure("BOUND_POLICY", "Cannot delete a bound policy.");

        quote.IsDeleted = true;
        quote.DeletedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        return Result.Success();
    }

    private static Dictionary<string, object> BuildQuoteContext(Quote qt)
    {
        var ctx = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["Status"]       = qt.Status.ToString(),
            ["SubmissionId"] = qt.SubmissionId,
            ["CarrierId"]    = qt.CarrierId,
        };
        ctx["EffectiveDate"]  = qt.EffectiveDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        ctx["ExpirationDate"] = qt.ExpirationDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (qt.BoundDate.HasValue)
            ctx["BoundDate"] = qt.BoundDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (qt.Submission != null)
        {
            ctx["UnderwriterId"] = qt.Submission.UnderwriterId;
            if (qt.Submission.AssistantUWId.HasValue)
                ctx["AssistantUWId"] = qt.Submission.AssistantUWId.Value;
        }
        return ctx;
    }

    private async Task<string> GenerateQuoteNumberAsync()
    {
        var year = DateTime.UtcNow.Year;
        var prefix = $"QTE-{year}-";
        var count = await Db.Set<Quote>()
            .IgnoreQueryFilters()
            .CountAsync(q => q.QuoteNumber.StartsWith(prefix));
        return $"{prefix}{(count + 1):D4}";
    }

    private async Task<string> GenerateTransactionNumberAsync()
    {
        var year = DateTime.UtcNow.Year;
        var prefix = $"TXN-{year}-";
        var count = await Db.Set<PolicyTransaction>()
            .IgnoreQueryFilters()
            .CountAsync(t => t.TransactionNumber.StartsWith(prefix));
        return $"{prefix}{(count + 1):D5}";
    }

    private static (string Code, string Message)? ValidateQuoteCreateOrUpdate(QuoteCreateDto dto)
    {
        var amountValidation = ValidateQuoteAmounts(dto.PremiumAmount, dto.TaxesAndFees);
        if (amountValidation is not null)
            return amountValidation;

        return ValidateCoverageDates(dto.EffectiveDate, dto.ExpirationDate);
    }

    private static (string Code, string Message)? ValidateQuoteAmounts(decimal premiumAmount, decimal taxesAndFees)
    {
        return premiumAmount < 0m || taxesAndFees < 0m
            ? ("INVALID_QUOTE_AMOUNT", "Premium amount and taxes/fees cannot be negative.")
            : null;
    }

    private static (string Code, string Message)? ValidateBindDates(QuoteBindDto dto)
    {
        if (dto.BoundDate == default)
            return ("INVALID_QUOTE_DATES", "Bound date is required.");

        return ValidateCoverageDates(dto.EffectiveDate, dto.ExpirationDate);
    }

    private static (string Code, string Message)? ValidateCoverageDates(DateOnly effectiveDate, DateOnly expirationDate)
    {
        if (effectiveDate == default || expirationDate == default)
            return ("INVALID_QUOTE_DATES", "Effective date and expiration date are required.");

        return expirationDate <= effectiveDate
            ? ("INVALID_QUOTE_DATES", "Expiration date must be after the effective date.")
            : null;
    }

    private async Task<(string Code, string Message)?> ValidateProgramSetupPathAsync(
        ProgramConfiguration? program,
        Guid carrierId,
        PolicyLineOfBusiness lineOfBusiness,
        Submission submission,
        DateOnly effectiveDate)
    {
        if (program is null)
            return null;

        var stateCode = submission.Insured?.State?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(stateCode) || stateCode.Length != 2)
            return ("INVALID_PROGRAM_STATE", "Insured state is required to validate the selected program setup.");

        var pathExists = await Db.Set<ProgramCarrierLobState>()
            .AnyAsync(s =>
                s.StateCode == stateCode &&
                s.IsActive &&
                s.EffectiveDate <= effectiveDate &&
                (s.ExpirationDate == null || s.ExpirationDate >= effectiveDate) &&
                s.ProgramCarrierLineOfBusiness.IsActive &&
                s.ProgramCarrierLineOfBusiness.LineOfBusiness == lineOfBusiness &&
                s.ProgramCarrierLineOfBusiness.EffectiveDate <= effectiveDate &&
                (s.ProgramCarrierLineOfBusiness.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ExpirationDate >= effectiveDate) &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.IsActive &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.CarrierId == carrierId &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.ProgramConfigurationId == program.Id &&
                s.ProgramCarrierLineOfBusiness.ProgramCarrier.EffectiveDate <= effectiveDate &&
                (s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate == null || s.ProgramCarrierLineOfBusiness.ProgramCarrier.ExpirationDate >= effectiveDate));

        return pathExists
            ? null
            : ("INVALID_PROGRAM_SETUP_PATH", "Selected carrier, line of business, and insured state are not active for this program.");
    }

    // Parse a submission's JSON-serialized LinesOfBusiness array into the LOB enum set.
    // Mirrors UnderwritingClearanceService so bind-time quote-LOB checks agree with clearance.
    private static IReadOnlySet<PolicyLineOfBusiness> ParseLinesOfBusiness(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return new HashSet<PolicyLineOfBusiness>();
        try
        {
            var names = JsonSerializer.Deserialize<string[]>(value) ?? [];
            return names
                .Select(name => Enum.TryParse<PolicyLineOfBusiness>(name, out var lob) ? lob : (PolicyLineOfBusiness?)null)
                .Where(lob => lob.HasValue)
                .Select(lob => lob!.Value)
                .ToHashSet();
        }
        catch
        {
            return new HashSet<PolicyLineOfBusiness>();
        }
    }

    private static string BuildControlBlockMessage(string action, IReadOnlyList<UnderwritingControlEnforcementResultDto> blockers)
    {
        var labels = blockers.Take(3).Select(b => b.Label);
        var suffix = blockers.Count > 3 ? $" and {blockers.Count - 3} more" : "";
        return $"Resolve published underwriting control blockers before {action}: {string.Join(", ", labels)}{suffix}.";
    }

    private async Task PopulateBoundPolicyIdsAsync(List<QuoteListItemDto> dtos)
    {
        var quoteIds = dtos.Select(d => d.Id).ToList();
        if (quoteIds.Count == 0) return;

        var policies = await Db.Set<Policy>()
            .Where(p => quoteIds.Contains(p.BoundQuoteId) && !p.IsDeleted)
            .Select(p => new { p.BoundQuoteId, p.Id })
            .ToListAsync();

        var policyMap = policies.ToDictionary(p => p.BoundQuoteId, p => p.Id);
        foreach (var dto in dtos)
        {
            if (policyMap.TryGetValue(dto.Id, out var policyId))
                dto.BoundPolicyId = policyId;
        }
    }

    private static QuoteListItemDto MapToListItemDto(Quote qt) => new()
    {
        Id = qt.Id,
        QuoteNumber = qt.QuoteNumber,
        SubmissionId = qt.SubmissionId,
        SubmissionNumber = qt.Submission?.SubmissionNumber ?? "",
        InsuredName = qt.Submission?.Insured?.DisplayName ?? "",
        CarrierName = qt.Carrier?.Name ?? "",
        LineOfBusiness = qt.LineOfBusiness,
        Status = qt.Status,
        PolicyNumber = qt.PolicyNumber,
        EffectiveDate = qt.EffectiveDate,
        ExpirationDate = qt.ExpirationDate,
        TotalPremium = qt.TotalPremium,
        HasCommissionOverride = qt.HasCommissionOverride,
        CreatedAt = qt.CreatedAt
    };

    private async Task<QuoteDto> MapToDtoWithPolicyAsync(Quote qt)
    {
        var dto = MapToDto(qt);
        if (qt.Status == QuoteStatus.Bound || qt.PolicyNumber != null)
        {
            dto.BoundPolicyId = await Db.Set<Policy>()
                .Where(p => p.BoundQuoteId == qt.Id && !p.IsDeleted)
                .OrderByDescending(p => p.BoundDate)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync();
        }

        return dto;
    }

    private async Task<bool> HasIncludedPolicyFormsAsync(Guid quoteId)
        => await Db.Set<QuotePolicyFormSelection>()
            .AnyAsync(f => f.QuoteId == quoteId && f.IsIncluded && !f.IsDeleted);

    private static QuoteDto MapToDto(Quote qt)
    {
        var premium = qt.PremiumAmount;
        var effectiveCarrier = qt.EffectiveCarrierRate;
        var effectiveSMM = qt.EffectiveSMMRate;
        var effectiveAgent = qt.EffectiveAgentRate;

        return new QuoteDto
        {
            Id = qt.Id,
            QuoteNumber = qt.QuoteNumber,
            SubmissionId = qt.SubmissionId,
            SubmissionNumber = qt.Submission?.SubmissionNumber ?? "",
            EndorsingPolicyId = qt.Submission?.EndorsingPolicyId,
            InsuredId = qt.Submission?.InsuredId ?? Guid.Empty,
            InsuredName = qt.Submission?.Insured?.DisplayName ?? "",
            ProgramId = qt.ProgramId,
            ProgramName = qt.Program?.Name,
            CarrierId = qt.CarrierId,
            CarrierName = qt.Carrier?.Name ?? "",
            LineOfBusiness = qt.LineOfBusiness,
            Status = qt.Status,
            PolicyNumber = qt.PolicyNumber,
            BoundDate = qt.BoundDate,
            IssuedDate = qt.IssuedDate,
            CancelledDate = qt.CancelledDate,
            EffectiveDate = qt.EffectiveDate,
            ExpirationDate = qt.ExpirationDate,
            PremiumAmount = qt.PremiumAmount,
            TaxesAndFees = qt.TaxesAndFees,
            TotalPremium = qt.TotalPremium,
            CarrierCommissionRate = qt.CarrierCommissionRate,
            SMMRetentionRate = qt.SMMRetentionRate,
            AgentCommissionRate = qt.AgentCommissionRate,
            CarrierCommissionAmount = Math.Round(premium * qt.CarrierCommissionRate, 2),
            SMMRetentionAmount = Math.Round(premium * qt.SMMRetentionRate, 2),
            AgentCommissionAmount = Math.Round(premium * qt.AgentCommissionRate, 2),
            CommissionOverride = qt.HasCommissionOverride ? new CommissionOverrideDto
            {
                CarrierRate = qt.CommissionOverrideCarrierRate!.Value,
                SMMRate = qt.CommissionOverrideSMMRate!.Value,
                AgentRate = qt.CommissionOverrideAgentRate!.Value,
                OverrideBy = qt.CommissionOverrideBy!.Value,
                OverrideAt = qt.CommissionOverrideAt!.Value,
                CarrierCommissionAmount = Math.Round(premium * effectiveCarrier, 2),
                SMMRetentionAmount = Math.Round(premium * effectiveSMM, 2),
                AgentCommissionAmount = Math.Round(premium * effectiveAgent, 2),
            } : null,
            CompanyId = qt.CompanyId,
            ProducerId = qt.ProducerId,
            IsFilingState = qt.IsFilingState,
            CoverageDescription = qt.CoverageDescription,
            Deductible = qt.Deductible,
            Limit = qt.Limit,
            UninsuredMotoristLimit = qt.UninsuredMotoristLimit,
            MedicalPaymentsLimit = qt.MedicalPaymentsLimit,
            CreatedAt = qt.CreatedAt
        };
    }
}
