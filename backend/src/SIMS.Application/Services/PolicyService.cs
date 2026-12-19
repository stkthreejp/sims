using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.DTOs.Attachments;
using SIMS.Application.DTOs.OutboundCommunications;
using SIMS.Application.DTOs.Policies;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.DTOs.Tasks;
using SIMS.Application.DTOs.Underwriting;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Policies;
using SIMS.Application.Security;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using System.Globalization;
using System.Text.Json;

namespace SIMS.Application.Services;

public class PolicyService : IPolicyService
{
    private const decimal LargeEndorsementPremiumChangeThreshold = 25000m;
    private const string NonRenewalNoticeTaskTypeName = "Prepare non-renewal notice";

    private readonly IServiceProvider _sp;
    private readonly IInvoicingService _invoicing;
    private readonly IVoidService _voids;
    private readonly IPolicyTransactionLifecycleService _transactionLifecycle;
    private readonly IPolicyVersionService _policyVersions;

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public PolicyService(
        IServiceProvider sp,
        IInvoicingService invoicing,
        IVoidService voids,
        IPolicyTransactionLifecycleService transactionLifecycle,
        IPolicyVersionService policyVersions)
    {
        _sp = sp;
        _invoicing = invoicing;
        _voids = voids;
        _transactionLifecycle = transactionLifecycle;
        _policyVersions = policyVersions;
    }

    public async Task<PagedResult<PolicyListItemDto>> GetAllAsync(QueryParameters query, UserAccessScope access)
    {
        var q = Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.RenewalSubmissions)
            .Where(p => !p.IsDeleted)
            .ForAccessScope(access)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.ToLower();
            q = q.Where(p =>
                p.PolicyNumber.ToLower().Contains(s) ||
                // Insured.DisplayName is computed (not mapped), so EF can't translate it: search
                // the columns it is built from. Searching the list used to 500.
                (p.Submission.Insured.CompanyName != null && p.Submission.Insured.CompanyName.ToLower().Contains(s)) ||
                (p.Submission.Insured.FirstName != null && p.Submission.Insured.FirstName.ToLower().Contains(s)) ||
                (p.Submission.Insured.LastName != null && p.Submission.Insured.LastName.ToLower().Contains(s)) ||
                p.Carrier.Name.ToLower().Contains(s));
        }

        var total = await q.CountAsync();

        q = query.SortDir.ToLower() == "desc"
            ? q.OrderByDescending(p => p.ExpirationDate)
            : q.OrderBy(p => p.ExpirationDate);

        var items = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        return new PagedResult<PolicyListItemDto>
        {
            Items = items.Select(MapToListItemDto),
            TotalCount = total,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }

    public async Task<IEnumerable<PolicyListItemDto>> GetByInsuredAsync(Guid insuredId, UserAccessScope access)
    {
        var items = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Where(p => p.Submission.InsuredId == insuredId && !p.IsDeleted)
            .ForAccessScope(access)
            .OrderByDescending(p => p.BoundDate)
            .ToListAsync();

        return items.Select(MapToListItemDto);
    }

    public async Task<Result<PolicyDto>> GetByIdAsync(Guid id, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.CancellationDetail)
                .ThenInclude(d => d!.NoticeTemplate)
            .Include(p => p.Transactions).ThenInclude(t => t.NonRenewalDetail)
                .ThenInclude(d => d!.NoticeTemplate)
            .Include(p => p.Transactions).ThenInclude(t => t.ReinstatementDetail)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
                .ThenInclude(d => d!.ReplacementQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
                .ThenInclude(d => d!.ReplacementPolicy)
            .Include(p => p.Versions)
            .Where(p => p.Id == id && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        return policy == null
            ? Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.")
            : Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyTransactionArtifactsDto>> GetTransactionArtifactsAsync(Guid policyId, Guid transactionId, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.CancellationDetail)
                .ThenInclude(d => d!.NoticeTemplate)
            .Include(p => p.Transactions).ThenInclude(t => t.NonRenewalDetail)
                .ThenInclude(d => d!.NoticeTemplate)
            .Include(p => p.Transactions).ThenInclude(t => t.ReinstatementDetail)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
                .ThenInclude(d => d!.ReplacementQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
                .ThenInclude(d => d!.ReplacementPolicy)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        if (policy == null)
            return Result<PolicyTransactionArtifactsDto>.Failure("NOT_FOUND", "Policy not found.");

        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyTransactionArtifactsDto>.Failure("TRANSACTION_NOT_FOUND", "Policy transaction not found.");

        var documentRows = await Db.Set<Attachment>()
            .AsNoTracking()
            .Include(a => a.UploadedBy)
            .Include(a => a.PolicyVersion)
            .Where(a => a.PolicyTransactionId == transactionId && !a.IsDeleted)
            .OrderBy(a => a.DocumentType)
            .ThenByDescending(a => a.CreatedAt)
            .ToListAsync();

        var documents = documentRows.Select(a => new AttachmentDto
            {
                Id = a.Id,
                EntityType = a.EntityType,
                DocumentType = a.DocumentType,
                PolicyTransactionId = a.PolicyTransactionId,
                PolicyVersionId = a.PolicyVersionId,
                PolicyVersionNumber = a.PolicyVersion != null ? a.PolicyVersion.VersionNumber : null,
                FileName = a.FileName,
                ContentType = a.ContentType,
                FileSizeBytes = a.FileSizeBytes,
                Description = a.Description,
                UploadedById = a.UploadedById,
                UploadedByName = a.UploadedBy?.FullName ?? "",
                CreatedAt = a.CreatedAt,
            })
            .ToList();

        var ratingRows = await Db.Set<QuoteRatingSnapshot>()
            .AsNoTracking()
            .Include(s => s.Lines)
            .Include(s => s.RatingPlanVersion)
            .Where(s => s.PolicyTransactionId == transactionId && !s.IsDeleted)
            .OrderByDescending(s => s.RatedAt)
            .ToListAsync();

        var ratingSnapshots = ratingRows.Select(s => new RatingResultDto
            {
                SnapshotId = s.Id,
                PolicyTransactionId = s.PolicyTransactionId,
                ManualPremium = s.ManualPremium,
                ScheduleModifier = s.ScheduleModifier,
                ScheduleModifierReason = s.ScheduleModifierReason,
                DebrisRemoval = s.DebrisRemoval,
                RentalReimbursement = s.RentalReimbursement,
                TowingStorageRecovery = s.TowingStorageRecovery,
                NewlyAcquiredEquipment = s.NewlyAcquiredEquipment,
                EndorsementPremium = s.EndorsementPremium,
                GrandTotalPremium = s.GrandTotalPremium,
                RatedAt = s.RatedAt,
                RatedById = s.RatedById,
                IsBoundSnapshot = s.IsBoundSnapshot,
                ScheduleMin = s.RatingPlanVersion.ScheduleMin,
                ScheduleMax = s.RatingPlanVersion.ScheduleMax,
                MinimumPremium = s.RatingPlanVersion.MinimumPremium,
                Lines = s.Lines
                    .OrderBy(l => l.ExposureRef)
                    .Select(l => new RatingLineDto
                    {
                        ExposureRef = l.ExposureRef,
                        LinePremium = l.LinePremium,
                        Inputs = l.Inputs,
                        FactorsApplied = l.FactorsApplied,
                    })
                    .ToList(),
            })
            .ToList();

        var invoices = await Db.Set<Invoice>()
            .AsNoTracking()
            .Where(i => i.PolicyTransactionId == transactionId)
            .OrderByDescending(i => i.InvoiceDate)
            .ThenByDescending(i => i.Id)
            .Select(i => new InvoiceSummaryDto(
                i.Id,
                i.InvoiceNumber,
                i.InvoiceDate,
                i.EffectiveDate,
                i.GrossPremium,
                i.TotalFees,
                i.TotalAmount,
                i.TotalAmount - i.ClearedAmount,
                i.InvoiceDate.AddDays(30),
                i.Status,
                i.PolicyTransactionId,
                transaction.TransactionNumber,
                transaction.TransactionType,
                i.PolicyVersionId,
                null))
            .ToListAsync();

        var communicationRows = await Db.Set<OutboundCommunication>()
            .AsNoTracking()
            .Include(c => c.CreatedBy)
            .Include(c => c.Attachments.Where(a => !a.IsDeleted))
            .Where(c => c.PolicyTransactionId == transactionId && !c.IsDeleted)
            .OrderByDescending(c => c.SentAt ?? c.CreatedAt)
            .ThenByDescending(c => c.CreatedAt)
            .ToListAsync();

        var communications = communicationRows.Select(c => new OutboundCommunicationListItemDto
            {
                Id = c.Id,
                EntityType = c.EntityType,
                EntityId = c.EntityId,
                PolicyTransactionId = c.PolicyTransactionId,
                Purpose = c.Purpose,
                ToAddress = c.ToAddress,
                ToName = c.ToName,
                FromAddress = c.FromAddress,
                Subject = c.Subject,
                Status = c.Status,
                GraphMessageId = c.GraphMessageId,
                GraphMessageWebLink = c.GraphMessageWebLink,
                SentAt = c.SentAt,
                CreatedByName = c.CreatedBy?.FullName ?? "",
                AttachmentCount = c.Attachments?.Count ?? 0,
                CreatedAt = c.CreatedAt,
            })
            .ToList();

        var complianceChecklists = await Db.Set<PolicyTransactionComplianceChecklist>()
            .AsNoTracking()
            .Include(c => c.Items)
            .Where(c => c.PolicyTransactionId == transactionId && !c.IsDeleted)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new PolicyTransactionComplianceChecklistDto
            {
                Id = c.Id,
                PolicyTransactionId = c.PolicyTransactionId,
                Purpose = c.Purpose,
                Items = c.Items
                    .Where(i => !i.IsDeleted)
                    .OrderBy(i => i.CreatedAt)
                    .Select(i => new PolicyTransactionComplianceChecklistItemDto
                    {
                        Id = i.Id,
                        Key = i.Key,
                        Label = i.Label,
                        IsCompleted = i.IsCompleted,
                        LegalRequirementSectionId = i.LegalRequirementSectionId,
                        CompletedById = i.CompletedById,
                        CompletedAt = i.CompletedAt,
                        Notes = i.Notes,
                        SnapshotJson = i.SnapshotJson,
                    })
                    .ToList(),
            })
            .ToListAsync();

        var approvals = await Db.Set<PolicyTransactionApproval>()
            .AsNoTracking()
            .Include(a => a.RequestedBy)
            .Include(a => a.DecisionBy)
            .Where(a => a.PolicyTransactionId == transactionId && !a.IsDeleted)
            .OrderByDescending(a => a.RequestedAt)
            .Select(a => new PolicyTransactionApprovalDto
            {
                Id = a.Id,
                PolicyTransactionId = a.PolicyTransactionId,
                ApprovalType = a.ApprovalType,
                RequestedById = a.RequestedById,
                RequestedByName = a.RequestedBy.FullName,
                RequestedAt = a.RequestedAt,
                DecisionById = a.DecisionById,
                DecisionByName = a.DecisionBy != null ? a.DecisionBy.FullName : null,
                DecisionAt = a.DecisionAt,
                Decision = a.Decision,
                Notes = a.Notes,
            })
            .ToListAsync();

        var now = DateTime.UtcNow;
        var tasks = await Db.Set<TaskInstance>()
            .AsNoTracking()
            .Include(t => t.TaskType)
            .Where(t => t.EntityType == TaskEntityType.PolicyTransaction && t.EntityId == transactionId && !t.IsDeleted)
            .OrderBy(t => t.Status)
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.DueDate)
            .Select(t => new TaskInstanceListItemDto
            {
                Id = t.Id,
                TaskTypeName = t.TaskType.Name,
                EntityType = t.EntityType,
                EntityId = t.EntityId,
                AssignedUserId = t.AssignedUserId,
                Status = t.Status,
                Priority = t.Priority,
                DueDate = t.DueDate,
                IsOverdue = t.Status != TaskInstanceStatus.Closed && t.Status != TaskInstanceStatus.Cancelled && t.DueDate < now,
                EscalationLevel = t.EscalationLevel,
                PolicyTransactionNumber = transaction.TransactionNumber,
                PolicyTransactionType = transaction.TransactionType,
                PolicyTransactionStatus = transaction.Status,
                CreatedAt = t.CreatedAt,
            })
            .ToListAsync();

        var versions = policy.Versions.ToDictionary(v => v.Id);
        return Result<PolicyTransactionArtifactsDto>.Success(new PolicyTransactionArtifactsDto
        {
            Transaction = MapToTransactionDto(transaction, versions),
            Documents = documents,
            RatingSnapshots = ratingSnapshots,
            Invoices = invoices,
            Communications = communications,
            ComplianceChecklists = complianceChecklists,
            Approvals = approvals,
            Tasks = tasks,
        });
    }

    public async Task<Result<PolicyIssuancePacketDto>> GetIssuancePacketAsync(Guid policyId, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.BoundQuote)
            .Include(p => p.Submission)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        if (policy == null)
            return Result<PolicyIssuancePacketDto>.Failure("NOT_FOUND", "Policy not found.");

        var quoteForms = (IQuotePolicyFormSelectionService)_sp.GetService(typeof(IQuotePolicyFormSelectionService))!;
        await quoteForms.GetOrSeedAsync(policy.BoundQuoteId);

        var forms = await Db.Set<QuotePolicyFormSelection>()
            .Include(f => f.PolicyFormTemplate)
                .ThenInclude(t => t.FieldMappings)
            .Where(f => f.QuoteId == policy.BoundQuoteId)
            .OrderBy(f => f.SequenceOrder)
            .ToListAsync();

        var formDtos = forms.Select(MapIssuanceForm).ToList();
        var readinessMessages = formDtos
            .Where(f => f.IsIncluded && f.ReadinessStatus == "Blocked" && !string.IsNullOrWhiteSpace(f.ReadinessMessage))
            .Select(f => $"{f.FormNumber}: {f.ReadinessMessage!}")
            .ToList();

        return Result<PolicyIssuancePacketDto>.Success(new PolicyIssuancePacketDto
        {
            PolicyId = policy.Id,
            BoundQuoteId = policy.BoundQuoteId,
            IsIssued = policy.IssuedDate.HasValue,
            IssuedDate = policy.IssuedDate,
            IncludedFormCount = formDtos.Count(f => f.IsIncluded),
            IsReady = readinessMessages.Count == 0 && formDtos.Any(f => f.IsIncluded),
            ReadinessMessages = readinessMessages,
            Forms = formDtos,
        });
    }

    public async Task<Result<PolicyDto>> IssueAsync(Guid policyId, IssuePolicyDto dto, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        if (policy == null)
            return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can be issued.");
        if (policy.IssuedDate.HasValue)
            return Result<PolicyDto>.Failure("ALREADY_ISSUED", "Policy has already been issued.");

        var referrals = (IUnderwritingReferralService?)_sp.GetService(typeof(IUnderwritingReferralService));
        if (referrals != null && await referrals.HasOpenRequiredReferralsAsync(policy.SubmissionId))
            return Result<PolicyDto>.Failure("REFERRAL_REQUIRED", "Resolve required underwriting referrals before issuing this policy.");

        var controlEnforcement = (IUnderwritingControlEnforcementService?)_sp.GetService(typeof(IUnderwritingControlEnforcementService));
        if (controlEnforcement != null)
        {
            var controlSummary = await controlEnforcement.EvaluatePolicyAsync(policy.Id, UnderwritingControlStage.Issue, access.UserId);
            if (controlSummary.HasBlockingResults)
                return Result<PolicyDto>.Failure("UNDERWRITING_CONTROL_BLOCKED", BuildControlBlockMessage("issuing", controlSummary.BlockingResults));
        }

        var checklist = (IQuoteChecklistService?)_sp.GetService(typeof(IQuoteChecklistService));
        if (checklist != null)
        {
            var issueDocuments = await checklist.GetForQuoteAsync(policy.BoundQuoteId, UserAccessScope.All(Guid.Empty), [UnderwritingControlStage.Issue]);
            if (!issueDocuments.IsSuccess)
                return Result<PolicyDto>.Failure(issueDocuments.ErrorCode ?? "REQUIRED_DOCUMENTS_ERROR", issueDocuments.ErrorMessage ?? "Unable to load required issue documents.");

            var incompleteRequiredDocuments = issueDocuments.Value!
                .Where(i => i.IsBlocker && !i.IsCompleted)
                .ToList();

            if (incompleteRequiredDocuments.Count > 0)
                return Result<PolicyDto>.Failure("REQUIRED_DOCUMENTS_INCOMPLETE", BuildRequiredDocumentsMessage(incompleteRequiredDocuments));
        }

        // Surplus lines fail-closed (WS12): re-check the home state's SL setup at issue, and refuse
        // a policy that was bound with a filing flag the setup disagrees with (its invoice would
        // carry the wrong SL tax).
        var surplusLines = await SurplusLinesComplianceGuard.EvaluateAsync(Db, ResolveFeeCalculation(), new SurplusLinesGuardContext(
            HomeState: policy.Submission?.Insured?.State,
            ProgramId: policy.ProgramId,
            CarrierId: policy.CarrierId,
            LineOfBusiness: policy.LineOfBusiness,
            AsOf: policy.EffectiveDate,
            GrossPremium: policy.PremiumAmount,
            CompanyId: policy.BoundQuote?.CompanyId,
            ProducerId: policy.BoundQuote?.ProducerId), "issuing");
        if (!surplusLines.IsSuccess)
            return Result<PolicyDto>.Failure(surplusLines.ErrorCode!, surplusLines.ErrorMessage!);
        if (policy.BoundQuote != null && policy.BoundQuote.IsFilingState != surplusLines.Value!.FilingRequired)
            return Result<PolicyDto>.Failure("SURPLUS_LINES_FILING_MISMATCH", surplusLines.Value.FilingRequired
                ? "This policy was bound as a non-filing state, but the surplus lines setup says SMM files in this state, so its invoice has no SL tax. Void the bind or correct the invoice before issuing."
                : "This policy was bound as a filing state, but the surplus lines setup says SMM does not file in this state, so its invoice carries SL tax it shouldn't. Void the bind or correct the invoice before issuing.");

        var packet = await GetIssuancePacketAsync(policyId, access);
        if (!packet.IsSuccess)
            return Result<PolicyDto>.Failure(packet.ErrorCode ?? "ISSUANCE_PACKET_ERROR", packet.ErrorMessage ?? "Unable to load issuance packet.");
        if (packet.Value!.IncludedFormCount == 0)
            return Result<PolicyDto>.Failure("FORMS_REQUIRED", "Review and include at least one policy form before issuing.");
        if (!packet.Value.IsReady)
            return Result<PolicyDto>.Failure("PACKET_NOT_READY", string.Join(" ", packet.Value.ReadinessMessages));

        var newBusinessTxn = policy.Transactions
            .Where(t => t.TransactionType == TransactionType.NewBusiness)
            .OrderByDescending(t => t.ProcessedAt)
            .FirstOrDefault();

        var assembly = (IPolicyAssemblyService)_sp.GetService(typeof(IPolicyAssemblyService))!;
        var assemblyResult = await assembly.AssembleAndFileAsync(policyId, access.UserId, policyVersionId: newBusinessTxn?.ResultingPolicyVersionId, policyTransactionId: newBusinessTxn?.Id, issuedDate: dto.IssuedDate);
        if (!assemblyResult.IsSuccess)
            return Result<PolicyDto>.Failure(assemblyResult.ErrorCode ?? "POLICY_PACKET_FAILED", assemblyResult.ErrorMessage ?? "Policy packet could not be assembled.");

        policy.IssuedDate = dto.IssuedDate;
        policy.UpdatedAt = DateTime.UtcNow;
        if (policy.BoundQuote != null)
        {
            policy.BoundQuote.IssuedDate = dto.IssuedDate;
            policy.BoundQuote.UpdatedAt = DateTime.UtcNow;
        }

        if (!string.IsNullOrWhiteSpace(dto.Notes))
        {
            if (newBusinessTxn != null)
                newBusinessTxn.Notes = string.IsNullOrWhiteSpace(newBusinessTxn.Notes)
                    ? dto.Notes.Trim()
                    : $"{newBusinessTxn.Notes}\n{dto.Notes.Trim()}";
        }

        if (newBusinessTxn != null)
        {
            var transitionResult = await _transactionLifecycle.TransitionAsync(newBusinessTxn, PolicyTransactionStatus.Completed, access.UserId, "Policy issued.");
            if (!transitionResult.IsSuccess)
                return Result<PolicyDto>.Failure(transitionResult.ErrorCode ?? "STATUS_TRANSITION_FAILED", transitionResult.ErrorMessage ?? "Policy transaction could not be completed.");
        }

        await Db.SaveChangesAsync();
        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    private IFeeCalculationService ResolveFeeCalculation() =>
        (IFeeCalculationService?)_sp.GetService(typeof(IFeeCalculationService)) ?? new FeeCalculationService(_sp);

    public async Task<Result<GeneratedDocumentDto>> GenerateIssuancePacketPreviewAsync(Guid policyId, UserAccessScope access)
    {
        var packet = await GetIssuancePacketAsync(policyId, access);
        if (!packet.IsSuccess)
            return Result<GeneratedDocumentDto>.Failure(packet.ErrorCode ?? "ISSUANCE_PACKET_ERROR", packet.ErrorMessage ?? "Unable to load issuance packet.");
        if (packet.Value!.IncludedFormCount == 0)
            return Result<GeneratedDocumentDto>.Failure("FORMS_REQUIRED", "Review and include at least one policy form before generating the preview packet.");
        if (!packet.Value.IsReady)
            return Result<GeneratedDocumentDto>.Failure("PACKET_NOT_READY", string.Join(" ", packet.Value.ReadinessMessages));

        var assembly = (IPolicyAssemblyService)_sp.GetService(typeof(IPolicyAssemblyService))!;
        return await assembly.AssembleAndFileAsync(policyId, access.UserId, isPreview: true);
    }

    public async Task<Result<VoidTestBindResultDto>> VoidTestBindAsync(Guid policyId, VoidTestBindDto dto, UserAccessScope access, bool isAdmin)
    {
        if (!isAdmin)
            return Result<VoidTestBindResultDto>.Failure("ADMIN_REQUIRED", "Only admins can void a test bind.");

        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();

        if (policy == null)
            return Result<VoidTestBindResultDto>.Failure("NOT_FOUND", "Policy not found.");
        if (!IsTestInsured(policy))
            return Result<VoidTestBindResultDto>.Failure("NOT_TEST_RECORD", "Only policies for test insureds can be voided this way.");
        if (policy.IssuedDate.HasValue)
            return Result<VoidTestBindResultDto>.Failure("POLICY_ISSUED", "Issued policies cannot be voided with the test bind cleanup.");
        if (policy.Status != PolicyStatus.Active)
            return Result<VoidTestBindResultDto>.Failure("INVALID_STATUS", "Only active, unissued test policies can be voided this way.");

        var activeTransactions = policy.Transactions.Where(t => !t.IsDeleted).ToList();
        if (activeTransactions.Count != 1 || activeTransactions[0].TransactionType != TransactionType.NewBusiness)
            return Result<VoidTestBindResultDto>.Failure("TRANSACTIONS_EXIST", "Only a simple new-business bind can be voided this way.");

        var transaction = activeTransactions[0];
        var invoice = await db.Set<Invoice>()
            .FirstOrDefaultAsync(i => i.PolicyTransactionId == transaction.Id && i.Status != "Voided");

        if (invoice != null && invoice.ClearedAmount > 0)
            return Result<VoidTestBindResultDto>.Failure("PAYMENTS_EXIST", "This invoice has payment activity. Void the cash activity first.");

        var payables = invoice == null
            ? new List<Payable>()
            : await db.Set<Payable>().Where(p => p.InvoiceId == invoice.Id).ToListAsync();

        if (payables.Any(p => p.PaidAmount > 0))
            return Result<VoidTestBindResultDto>.Failure("DISBURSEMENTS_EXIST", "This bind has payable payment activity and cannot be test-voided.");

        await using var dbTransaction = await db.Database.BeginTransactionAsync();

        Guid? reversalTransactionId = null;
        if (invoice != null)
        {
            var voidResult = await _voids.VoidInvoiceAsync(
                invoice.Id,
                string.IsNullOrWhiteSpace(dto.Reason) ? "Void test bind" : dto.Reason,
                access.UserId,
                isAdmin);

            if (!voidResult.Success)
                return Result<VoidTestBindResultDto>.Failure(voidResult.ErrorCode ?? "INVOICE_VOID_FAILED", voidResult.ErrorMessage ?? "Invoice could not be voided.");

            reversalTransactionId = voidResult.ReversalTransactionId;
            foreach (var payable in payables)
                payable.Status = "Voided";
        }

        var policyNumber = policy.PolicyNumber;
        var quoteId = policy.BoundQuoteId;

        policy.BoundQuote.Status = QuoteStatus.Quoted;
        policy.BoundQuote.PolicyNumber = null;
        policy.BoundQuote.BoundDate = null;
        policy.BoundQuote.IssuedDate = null;
        policy.BoundQuote.CancelledDate = null;

        transaction.IsDeleted = true;
        transaction.DeletedAt = DateTime.UtcNow;
        transaction.Notes = string.IsNullOrWhiteSpace(dto.Reason)
            ? "Voided as test bind cleanup."
            : $"Voided as test bind cleanup: {dto.Reason}";

        policy.IsDeleted = true;
        policy.DeletedAt = DateTime.UtcNow;

        var usage = await db.Set<PolicyNumberSequenceUsage>()
            .FirstOrDefaultAsync(u => u.PolicyId == policy.Id || (u.QuoteId == quoteId && u.FullPolicyNumber == policyNumber));
        if (usage != null)
        {
            usage.PolicyId = null;
            usage.IsDeleted = true;
            usage.DeletedAt = DateTime.UtcNow;
        }

        await RecalculateSubmissionStatusAsync(policy.SubmissionId);
        await db.SaveChangesAsync();
        await dbTransaction.CommitAsync();

        return Result<VoidTestBindResultDto>.Success(new VoidTestBindResultDto
        {
            PolicyId = policy.Id,
            QuoteId = quoteId,
            PolicyNumber = policyNumber,
            VoidedInvoiceId = invoice?.Id,
            ReversalTransactionId = reversalTransactionId,
        });
    }

    private static PolicyIssuanceFormDto MapIssuanceForm(QuotePolicyFormSelection form)
    {
        var readiness = GetFormReadiness(form.PolicyFormTemplate);
        return new PolicyIssuanceFormDto
        {
            Id = form.Id,
            PolicyFormTemplateId = form.PolicyFormTemplateId,
            FormNumber = form.PolicyFormTemplate.FormNumber,
            FormName = form.PolicyFormTemplate.Name,
            EditionDate = form.PolicyFormTemplate.EditionDate,
            SequenceOrder = form.SequenceOrder,
            FormType = form.FormType,
            IsIncluded = form.IsIncluded,
            IsSystemGenerated = form.IsSystemGenerated,
            FileName = form.PolicyFormTemplate.FileName,
            ReadinessStatus = readiness.Status,
            ReadinessMessage = readiness.Message,
        };
    }

    private static (string Status, string? Message) GetFormReadiness(PolicyFormTemplate template)
    {
        // Forms authored in the Document Library render from their HTML template at assembly
        // (PolicyAssemblyService.PrepareFormPdfAsync), so they need no uploaded file.
        if (template.DocumentTemplateId.HasValue)
            return ("Ready", null);

        if (string.IsNullOrWhiteSpace(template.StoragePath) || string.IsNullOrWhiteSpace(template.FileName))
            return ("Blocked", "No file has been uploaded for this form.");

        var extension = Path.GetExtension(template.FileName).ToLowerInvariant();
        if (extension is not ".pdf" and not ".doc" and not ".docx" and not ".html" and not ".htm")
            return ("Blocked", "Only PDF, DOC, DOCX, and HTML forms can be assembled.");

        if (template.IsFillable && !template.FieldMappings.Any(m => !string.IsNullOrWhiteSpace(m.PdfFieldName) && !string.IsNullOrWhiteSpace(m.DataPath)))
            return ("Warning", "Fillable PDF has no mapped fields; it will be included as uploaded.");

        return ("Ready", null);
    }

    public async Task<Result<PolicyTransactionDto>> AddEndorsementAsync(
        Guid policyId, CreateEndorsementDto dto, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyTransactionDto>.Failure("INVALID_STATUS", "Only active policies can be endorsed.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "starting an endorsement");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var txnNumber = await GenerateTransactionNumberAsync();
        var txn = new PolicyTransaction
        {
            PolicyId = policyId,
            TransactionType = TransactionType.Endorsement,
            Status = PolicyTransactionStatus.Submitted,
            TransactionNumber = txnNumber,
            EffectiveDate = dto.EffectiveDate,
            SourceQuoteId = policy.BoundQuoteId,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            PremiumBefore = policy.TotalPremium,
            PremiumChange = dto.PremiumChange,
            NewTotalPremium = policy.TotalPremium + dto.PremiumChange,
            PremiumAfter = policy.TotalPremium + dto.PremiumChange,
            EndorsementDescription = dto.EndorsementDescription,
            ReasonText = dto.EndorsementDescription,
            Notes = dto.Notes,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
        };

        Db.Set<PolicyTransaction>().Add(txn);
        await Db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(txn, access.UserId, "Endorsement transaction submitted.");
        await Db.Entry(txn).Reference(t => t.ProcessedBy).LoadAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(txn));
    }

    public async Task<Result<PolicyTransactionDto>> IssueEndorsementAsync(
        Guid policyId,
        Guid txnId,
        IssueEndorsementDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var txn = await Db.Set<PolicyTransaction>()
            .Include(t => t.Policy).ThenInclude(p => p.BoundQuote)
            .Include(t => t.Policy).ThenInclude(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(t => t.Policy).ThenInclude(p => p.Submission).ThenInclude(s => s.Locations)
            .Include(t => t.Policy).ThenInclude(p => p.Submission).ThenInclude(s => s.Vehicles)
            .Include(t => t.ProcessedBy)
            .Where(t => t.Id == txnId && t.PolicyId == policyId)
            .Where(t =>
                access.CanAccessAllBusinessData ||
                t.Policy.Submission.CreatedById == access.UserId ||
                t.Policy.Submission.UnderwriterId == access.UserId ||
                t.Policy.Submission.AssistantUWId == access.UserId ||
                t.Policy.BoundQuote.CreatedById == access.UserId)
            .FirstOrDefaultAsync();

        if (txn == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Endorsement not found.");
        if (txn.TransactionType != TransactionType.Endorsement)
            return Result<PolicyTransactionDto>.Failure("INVALID_TYPE", "Transaction is not an endorsement.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(txn.Policy.BoundQuoteId, "issuing an endorsement");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        if (dto.EffectiveDate.HasValue) txn.EffectiveDate = dto.EffectiveDate.Value;

        var draftWorkflow = new EndorsementDraftWorkflow(Db);
        Quote? draftQuote = null;
        EndorsementPreviewDto? draftPreview = null;
        if (txn.EndorsementQuoteId.HasValue)
        {
            if (txn.EffectiveDate < txn.Policy.EffectiveDate || txn.EffectiveDate > txn.Policy.ExpirationDate)
                return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Endorsement effective date must be within the policy term.");
            draftQuote = await Db.Set<Quote>().FirstOrDefaultAsync(q => q.Id == txn.EndorsementQuoteId.Value && !q.IsDeleted);
            if (draftQuote == null)
                return Result<PolicyTransactionDto>.Failure("DRAFT_NOT_FOUND", "The endorsement draft could not be found.");
            draftPreview = await draftWorkflow.BuildPreviewAsync(txn.Policy, txn);
            if (draftPreview.RerateRequired)
                return Result<PolicyTransactionDto>.Failure("RERATE_REQUIRED", "Re-rate the endorsement draft quote before issuing.");

            var premiumChange = draftPreview.CalculatedPremiumChange;
            if (dto.PremiumChange.HasValue && dto.PremiumChange.Value != draftPreview.CalculatedPremiumChange)
            {
                if (string.IsNullOrWhiteSpace(dto.PremiumOverrideReason))
                    return Result<PolicyTransactionDto>.Failure("OVERRIDE_REASON_REQUIRED", "Give a reason when overriding the calculated endorsement premium.");
                premiumChange = dto.PremiumChange.Value;
                txn.Notes = string.IsNullOrWhiteSpace(txn.Notes)
                    ? $"Premium override: {dto.PremiumOverrideReason.Trim()} (calculated {draftPreview.CalculatedPremiumChange:C0})"
                    : $"{txn.Notes}\nPremium override: {dto.PremiumOverrideReason.Trim()} (calculated {draftPreview.CalculatedPremiumChange:C0})";
            }
            txn.PremiumBefore = txn.Policy.TotalPremium;
            txn.PremiumChange = premiumChange;
            txn.NewTotalPremium = txn.Policy.TotalPremium + premiumChange;
            txn.PremiumAfter = txn.NewTotalPremium;
            txn.EndorsementChangesJson = EndorsementDraftWorkflow.SerializeChanges(draftPreview.Changes);
        }
        else if (dto.PremiumChange.HasValue)
        {
            txn.PremiumBefore ??= txn.Policy.TotalPremium;
            txn.PremiumChange = dto.PremiumChange.Value;
            txn.NewTotalPremium = txn.Policy.TotalPremium + dto.PremiumChange.Value;
            txn.PremiumAfter = txn.NewTotalPremium;
        }
        txn.PremiumAfter ??= txn.NewTotalPremium;

        // Return-premium endorsements (WS11) issue like any other: the invoice below posts as a
        // credit note with the commission charged back and SL tax/stamping reversed.
        if (txn.PremiumChange < 0)
            txn.PremiumCalculationMethod ??= ReturnPremiumMethods.ProRata;

        var quote = txn.Policy.BoundQuote;
        var submission = txn.Policy.Submission;
        if (quote == null || submission == null)
            return Result<PolicyTransactionDto>.Failure(
                "INVOICE_CONTEXT_MISSING",
                "Endorsement invoice context is missing.");

        var authorityGate = await EnsureLargeEndorsementAuthorityAsync(txn, access.UserId, currentUserPermissions ?? Array.Empty<string>());
        if (!authorityGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);

        // Surplus lines fail-closed (WS12): the endorsement invoice follows the state's SL setup.
        var surplusLines = await SurplusLinesComplianceGuard.EvaluateAsync(Db, ResolveFeeCalculation(), new SurplusLinesGuardContext(
            HomeState: submission.Insured?.State,
            ProgramId: quote.ProgramId,
            CarrierId: txn.Policy.CarrierId,
            LineOfBusiness: quote.LineOfBusiness,
            AsOf: txn.EffectiveDate,
            GrossPremium: txn.PremiumChange,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LocationCount: submission.Locations?.Count(l => !l.IsDeleted) ?? 1,
            VehicleCount: submission.Vehicles?.Count(v => !v.IsDeleted) ?? 1,
            IsEndorsement: true), "issuing this endorsement");
        if (!surplusLines.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(surplusLines.ErrorCode!, surplusLines.ErrorMessage!);

        await using var dbTransaction = Db.Database.IsRelational() && Db.Database.CurrentTransaction == null
            ? await Db.Database.BeginTransactionAsync()
            : null;

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(txn.Policy, access.UserId);
        var transitionResult = await _transactionLifecycle.TransitionAsync(txn, PolicyTransactionStatus.Issued, access.UserId, "Endorsement issued.");
        if (!transitionResult.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(transitionResult.ErrorCode ?? "STATUS_TRANSITION_FAILED", transitionResult.ErrorMessage ?? "Endorsement status could not be updated.");

        txn.Policy.TotalPremium = txn.NewTotalPremium;
        txn.Policy.PremiumAmount += txn.PremiumChange;
        PolicyVersion policyVersion;
        if (draftQuote != null && draftPreview != null)
        {
            await draftWorkflow.ApplyDraftAsync(txn.Policy, draftQuote);
            var draftSnapshotId = await draftWorkflow.GetLatestDraftSnapshotIdAsync(draftQuote.Id);
            policyVersion = await _policyVersions.CreateVersionAsync(
                txn.Policy, txn, priorVersion, access.UserId, draftSnapshotId, draftPreview.NewAnnualPremium);
        }
        else
        {
            policyVersion = await _policyVersions.CreateVersionAsync(txn.Policy, txn, priorVersion, access.UserId);
        }
        await Db.SaveChangesAsync();

        // Auto-create invoice
        var req = new CreateInvoiceRequest(
            EffectiveDate: txn.EffectiveDate,
            GrossPremium: txn.PremiumChange,
            StateCode: submission.Insured?.State ?? "",
            IsEndorsement: true,
            IsFilingState: surplusLines.Value!.FilingRequired,
            CarrierId: txn.Policy.CarrierId,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LineOfBusiness: quote.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: submission.Locations?.Count(l => !l.IsDeleted) ?? 1,
            VehicleCount: submission.Vehicles?.Count(v => !v.IsDeleted) ?? 1,
            PolicyTransactionId: txn.Id,
            PolicyVersionId: policyVersion.Id,
            ProgramConfigurationId: quote.ProgramId
        );
        var invoiceResult = await _invoicing.BindAsync(req, access.UserId);
        if (!invoiceResult.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(
                invoiceResult.ErrorCode ?? "INVOICE_FAILED",
                invoiceResult.ErrorMessage ?? "Endorsement invoice could not be created.");

        if (!dto.SkipDocument)
        {
            var templateId = dto.DocumentTemplateId ?? await ResolveDefaultEndorsementTemplateIdAsync();
            var documents = templateId.HasValue ? (IDocumentGenerationService?)_sp.GetService(typeof(IDocumentGenerationService)) : null;
            if (templateId.HasValue && documents != null)
            {
                var documentResult = await documents.GenerateForPolicyTransactionAsync(
                    templateId.Value, txn.PolicyId, txn.Id, DocumentType.Endorsement, access.UserId);
                if (!documentResult.IsSuccess)
                    return Result<PolicyTransactionDto>.Failure(
                        documentResult.ErrorCode ?? "ENDORSEMENT_DOCUMENT_FAILED",
                        $"Endorsement document could not be generated: {documentResult.ErrorMessage}");
            }
        }

        if (dbTransaction != null)
            await dbTransaction.CommitAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(txn));
    }

    public async Task<Result<PolicyTransactionDto>> StartEndorsementDraftAsync(
        Guid policyId, StartEndorsementDraftDto dto, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Transactions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyTransactionDto>.Failure("INVALID_STATUS", "Only active policies can be endorsed.");
        if (dto.EffectiveDate < policy.EffectiveDate || dto.EffectiveDate > policy.ExpirationDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Endorsement effective date must be within the policy term.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "starting an endorsement");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);
        if (policy.Transactions.Any(t => t.TransactionType == TransactionType.Endorsement
            && t.EndorsementQuoteId != null
            && !t.IsDeleted
            && t.Status is not (PolicyTransactionStatus.Issued or PolicyTransactionStatus.Completed or PolicyTransactionStatus.Declined or PolicyTransactionStatus.Withdrawn or PolicyTransactionStatus.Voided)))
            return Result<PolicyTransactionDto>.Failure("DRAFT_ALREADY_OPEN", "This policy already has an endorsement draft in progress. Issue or discard it first.");

        await using var dbTransaction = Db.Database.IsRelational() && Db.Database.CurrentTransaction == null
            ? await Db.Database.BeginTransactionAsync()
            : null;

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        var sequence = policy.Transactions.Count(t => t.TransactionType == TransactionType.Endorsement) + 1;
        var draft = await new EndorsementDraftWorkflow(Db).CreateDraftCopyAsync(policy, sequence, access.UserId);

        var txn = new PolicyTransaction
        {
            PolicyId = policyId,
            TransactionType = TransactionType.Endorsement,
            Status = PolicyTransactionStatus.Submitted,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = dto.EffectiveDate,
            SourceQuoteId = policy.BoundQuoteId,
            EndorsementQuoteId = draft.Quote.Id,
            PriorPolicyVersionId = priorVersion.Id,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            PremiumBefore = policy.TotalPremium,
            PremiumChange = 0m,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            EndorsementDescription = dto.EndorsementDescription?.Trim(),
            ReasonText = dto.EndorsementDescription?.Trim(),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
        };
        Db.Set<PolicyTransaction>().Add(txn);
        await Db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(txn, access.UserId, "Endorsement draft started.");
        if (dbTransaction != null)
            await dbTransaction.CommitAsync();
        await Db.Entry(txn).Reference(t => t.ProcessedBy).LoadAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(txn));
    }

    public async Task<Result<EndorsementPreviewDto>> GetEndorsementPreviewAsync(Guid policyId, Guid txnId, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<EndorsementPreviewDto>.Failure("NOT_FOUND", "Policy not found.");
        var txn = await Db.Set<PolicyTransaction>()
            .FirstOrDefaultAsync(t => t.Id == txnId && t.PolicyId == policyId && !t.IsDeleted);
        if (txn == null || txn.TransactionType != TransactionType.Endorsement)
            return Result<EndorsementPreviewDto>.Failure("NOT_FOUND", "Endorsement not found.");
        if (!txn.EndorsementQuoteId.HasValue)
            return Result<EndorsementPreviewDto>.Failure("NO_DRAFT", "This endorsement was entered as a manual premium change and has no draft to compare.");

        return Result<EndorsementPreviewDto>.Success(await new EndorsementDraftWorkflow(Db).BuildPreviewAsync(policy, txn));
    }

    public async Task<Result<PolicyTransactionDto>> DiscardEndorsementDraftAsync(Guid policyId, Guid txnId, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        var txn = await Db.Set<PolicyTransaction>()
            .Include(t => t.ProcessedBy)
            .FirstOrDefaultAsync(t => t.Id == txnId && t.PolicyId == policyId && !t.IsDeleted);
        if (txn == null || txn.TransactionType != TransactionType.Endorsement)
            return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Endorsement not found.");
        if (txn.ResultingPolicyVersionId.HasValue)
            return Result<PolicyTransactionDto>.Failure("ALREADY_ISSUED", "An issued endorsement cannot be discarded.");

        var transition = await _transactionLifecycle.TransitionAsync(txn, PolicyTransactionStatus.Withdrawn, access.UserId, "Endorsement draft discarded.");
        if (!transition.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(transition.ErrorCode ?? "STATUS_TRANSITION_FAILED", transition.ErrorMessage ?? "Endorsement could not be discarded.");
        if (txn.EndorsementQuoteId.HasValue)
            await new EndorsementDraftWorkflow(Db).DiscardDraftAsync(txn.EndorsementQuoteId.Value);
        await Db.SaveChangesAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(txn));
    }

    public async Task<Result<QuoteDto>> CreateRenewalQuoteAsync(Guid policyId, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.BoundQuote)
            .Include(p => p.Submission)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<QuoteDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<QuoteDto>.Failure("INVALID_STATUS", "Only active policies can be renewed.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "starting a renewal");
        if (!postBindGate.IsSuccess)
            return Result<QuoteDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var quoteService = (IQuoteService)_sp.GetService(typeof(IQuoteService))!;
        var source = policy.BoundQuote;

        var renewalDto = new QuoteCreateDto
        {
            SubmissionId = policy.SubmissionId,
            ProgramId = source?.ProgramId ?? policy.ProgramId,
            CarrierId = policy.CarrierId,
            LineOfBusiness = policy.LineOfBusiness,
            EffectiveDate = policy.ExpirationDate,
            ExpirationDate = policy.ExpirationDate.AddYears(1),
            PremiumAmount = policy.PremiumAmount,
            TaxesAndFees = policy.TaxesAndFees,
            CompanyId = source?.CompanyId,
            ProducerId = source?.ProducerId,
            IsFilingState = source?.IsFilingState ?? false,
            CoverageDescription = source?.CoverageDescription,
            Deductible = source?.Deductible,
            Limit = source?.Limit,
            UninsuredMotoristLimit = source?.UninsuredMotoristLimit,
            MedicalPaymentsLimit = source?.MedicalPaymentsLimit,
        };

        var renewalResult = await quoteService.CreateAsync(renewalDto, access.UserId);
        if (!renewalResult.IsSuccess || renewalResult.Value == null)
            return renewalResult;

        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            TransactionType = TransactionType.Renewal,
            Status = PolicyTransactionStatus.Submitted,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = policy.ExpirationDate,
            ExpirationDate = policy.ExpirationDate.AddYears(1),
            PriorPolicyId = policy.Id,
            SourceQuoteId = policy.BoundQuoteId,
            RenewalQuoteId = renewalResult.Value.Id,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            PremiumBefore = policy.TotalPremium,
            PremiumChange = 0m,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
        };
        Db.Set<PolicyTransaction>().Add(transaction);
        await Db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Renewal transaction submitted.");

        return renewalResult;
    }

    public async Task<Result<PolicyDto>> CancelAsync(Guid policyId, CancelPolicyDto dto, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can be cancelled.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "cancelling this policy");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return Result<PolicyDto>.Failure("REASON_REQUIRED", "Cancellation reason is required.");
        if (dto.CancelledDate < policy.EffectiveDate || dto.CancelledDate > policy.ExpirationDate)
            return Result<PolicyDto>.Failure("INVALID_DATE", "Cancellation date must be within the policy term.");
        if (dto.ComplianceChecklist.Count == 0 || dto.ComplianceChecklist.Any(i => !i.IsCompleted))
            return Result<PolicyDto>.Failure("COMPLIANCE_REVIEW_REQUIRED", "Complete the cancellation compliance checklist before cancelling the policy.");

        var state = NormalizeState(policy.Submission?.Insured?.State);
        var legalRequirementIds = dto.LegalRequirementSectionIds
            .Concat(dto.ComplianceChecklist.SelectMany(i => i.RequirementSectionIds))
            .Distinct()
            .ToArray();
        var legalRequirements = legalRequirementIds.Length == 0
            ? await GetCancellationRequirementQuery(state).ToListAsync()
            : await GetCancellationRequirementQuery(state)
                .Where(r => legalRequirementIds.Contains(r.Id))
                .ToListAsync();
        var legalSnapshot = legalRequirements.Select(r => new
        {
            r.Id,
            r.State,
            r.Category,
            r.Topic,
            r.RequirementText,
            r.Citations,
            r.LastVerifiedAt
        }).ToList();

        if (dto.PremiumChange > 0)
            return Result<PolicyDto>.Failure("INVALID_RETURN_PREMIUM", "A cancellation cannot charge additional premium.");
        string calculationMethod;
        string calculationJson;
        decimal premiumChange;
        bool isFlatCancellation;
        if (dto.PremiumChange != 0)
        {
            calculationMethod = "Manual";
            premiumChange = dto.PremiumChange;
            isFlatCancellation = false;
            calculationJson = JsonSerializer.Serialize(new { Method = "Manual", ReturnPremium = premiumChange });
        }
        else
        {
            var calculation = await CalculateReturnPremiumAsync(policy, dto.CancelledDate, dto.ReturnPremiumMethod);
            if (!calculation.IsSuccess)
                return Result<PolicyDto>.Failure(calculation.ErrorCode!, calculation.ErrorMessage!);
            calculationMethod = calculation.Value!.Method;
            premiumChange = calculation.Value.ReturnPremium;
            isFlatCancellation = calculation.Value.Method == ReturnPremiumMethods.Flat;
            calculationJson = JsonSerializer.Serialize(calculation.Value);
        }

        await using var dbTransaction = Db.Database.IsRelational() && Db.Database.CurrentTransaction == null
            ? await Db.Database.BeginTransactionAsync()
            : null;

        var premiumBefore = policy.TotalPremium;
        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        policy.Status = PolicyStatus.Cancelled;
        policy.CancelledDate = dto.CancelledDate;
        policy.TotalPremium += premiumChange;
        policy.PremiumAmount += premiumChange;
        policy.UpdatedAt = DateTime.UtcNow;

        var cancellationTransaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.Cancellation,
            Status = PolicyTransactionStatus.Issued,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = dto.CancelledDate,
            SourceQuoteId = policy.BoundQuoteId,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            IssuedById = access.UserId,
            IssuedAt = DateTime.UtcNow,
            ReasonText = dto.Reason.Trim(),
            CancellationReason = dto.Reason.Trim(),
            CancellationMethod = string.IsNullOrWhiteSpace(dto.Method) ? "Written Notice" : dto.Method.Trim(),
            CancellationComplianceChecklistJson = JsonSerializer.Serialize(dto.ComplianceChecklist),
            CancellationLegalRequirementSnapshotJson = JsonSerializer.Serialize(legalSnapshot),
            PremiumCalculationMethod = calculationMethod,
            PremiumCalculationJson = calculationJson,
            PremiumBefore = premiumBefore,
            PremiumChange = premiumChange,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
            Notes = dto.Notes
        };
        Db.Set<PolicyTransaction>().Add(cancellationTransaction);
        Db.Set<PolicyTransactionComplianceChecklist>().Add(BuildComplianceChecklist(
            cancellationTransaction,
            dto.ComplianceChecklist,
            legalRequirements,
            access.UserId));

        await Db.SaveChangesAsync();
        var cancellationVersion = await _policyVersions.CreateVersionAsync(policy, cancellationTransaction, priorVersion, access.UserId);
        await _transactionLifecycle.RecordCreatedAsync(cancellationTransaction, access.UserId, "Cancellation transaction issued.");
        var booking = await BookPremiumChangeInvoiceAsync(policy, cancellationTransaction, cancellationVersion.Id, "Cancellation", isFlatCancellation, access.UserId);
        if (!booking.IsSuccess)
            return Result<PolicyDto>.Failure(booking.ErrorCode!, booking.ErrorMessage!);
        if (dbTransaction != null)
            await dbTransaction.CommitAsync();
        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyTransactionDto>> IssueCancellationNoticeAsync(Guid policyId, IssueCancellationNoticeDto dto, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyTransactionDto>.Failure("INVALID_STATUS", "Only active policies can be cancelled.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "issuing a cancellation notice");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var reason = CancellationReasonLibrary.GetByCode(dto.ReasonCode);
        if (reason == null)
            return Result<PolicyTransactionDto>.Failure("INVALID_CANCELLATION_REASON", "Cancellation reason code was not found.");
        if (dto.NoticeRequirementDays <= 0)
            return Result<PolicyTransactionDto>.Failure("INVALID_NOTICE_DAYS", "Notice requirement days must be greater than zero.");
        if (dto.MailingDays < 0)
            return Result<PolicyTransactionDto>.Failure("INVALID_MAILING_DAYS", "Mailing days cannot be negative.");

        string resolvedReason;
        try
        {
            resolvedReason = reason.Resolve(dto.ReasonInputs);
        }
        catch (InvalidOperationException ex)
        {
            return Result<PolicyTransactionDto>.Failure("REASON_INPUT_REQUIRED", ex.Message);
        }

        var cancellationEffectiveDate = dto.NoticeMailingDate.AddDays(dto.NoticeRequirementDays + dto.MailingDays);
        if (cancellationEffectiveDate < policy.EffectiveDate || cancellationEffectiveDate > policy.ExpirationDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Cancellation date must be within the policy term.");

        // Statutory minimum notice (WS13): fail closed when the state has no rule.
        var noticeRule = await ResolveNoticeRuleAsync(policy, NoticeRuleType.Cancellation, reason.Code, dto.NoticeMailingDate);
        if (!noticeRule.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(noticeRule.ErrorCode!, noticeRule.ErrorMessage!);
        var noticeDaysProblem = NoticeRequirementRuleResolver.CheckDays(noticeRule.Value!, dto.NoticeRequirementDays, dto.MailingDays);
        if (noticeDaysProblem is not null)
            return Result<PolicyTransactionDto>.Failure("NOTICE_BELOW_STATUTORY_MINIMUM", noticeDaysProblem);

        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.Cancellation,
            Status = PolicyTransactionStatus.NoticeSent,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = cancellationEffectiveDate,
            SourceQuoteId = policy.BoundQuoteId,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            ReasonCode = reason.Code,
            ReasonText = resolvedReason,
            CancellationReason = reason.Label,
            CancellationMethod = string.IsNullOrWhiteSpace(dto.Method) ? "Written Notice" : dto.Method.Trim(),
            PremiumBefore = policy.TotalPremium,
            PremiumChange = 0m,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
            Notes = dto.Notes,
        };

        var detail = new PolicyCancellationDetail
        {
            PolicyTransaction = transaction,
            ReasonCode = reason.Code,
            ReasonLabel = reason.Label,
            ReasonCategory = reason.Category,
            ReasonLanguageTemplate = reason.LanguageTemplate,
            ReasonInputsJson = JsonSerializer.Serialize(dto.ReasonInputs),
            ResolvedReasonLanguage = resolvedReason,
            NoticeMailingDate = dto.NoticeMailingDate,
            NoticeRequirementDays = dto.NoticeRequirementDays,
            MailingDays = dto.MailingDays,
            CancellationEffectiveDate = cancellationEffectiveDate,
            Method = string.IsNullOrWhiteSpace(dto.Method) ? "Written Notice" : dto.Method.Trim(),
            NoticeTemplateId = dto.NoticeTemplateId,
            NoticeRuleId = noticeRule.Value!.Id,
            StatutoryMinimumNoticeDays = noticeRule.Value!.MinimumNoticeDays,
            StatutoryMinimumMailingDays = noticeRule.Value!.MinimumMailingDays,
            StatutoryCitation = noticeRule.Value!.Citation,
        };
        transaction.CancellationDetail = detail;

        Db.Set<PolicyTransaction>().Add(transaction);
        Db.Set<PolicyCancellationDetail>().Add(detail);
        await Db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Cancellation notice issued.");

        var noticeTemplateId = dto.NoticeTemplateId ?? await ResolveDefaultCancellationNoticeTemplateIdAsync();
        if (noticeTemplateId.HasValue)
        {
            var documents = (IDocumentGenerationService?)_sp.GetService(typeof(IDocumentGenerationService));
            if (documents != null)
            {
                var documentResult = await documents.GenerateForPolicyTransactionAsync(
                    noticeTemplateId.Value,
                    policy.Id,
                    transaction.Id,
                    DocumentType.CancellationNonRenewal,
                    access.UserId);
                if (!documentResult.IsSuccess)
                    return Result<PolicyTransactionDto>.Failure(documentResult.ErrorCode ?? "NOTICE_GENERATION_FAILED", documentResult.ErrorMessage ?? "Cancellation notice could not be generated.");

                // A copy of the same Doc Library notice for each loss payee / additional insured,
                // addressed through the {{Recipient.*}} merge fields.
                var copies = await GenerateAdditionalInterestNoticeCopiesAsync(documents, noticeTemplateId.Value, policy, transaction, access.UserId);
                if (!copies.IsSuccess)
                    return Result<PolicyTransactionDto>.Failure(copies.ErrorCode ?? "NOTICE_GENERATION_FAILED", copies.ErrorMessage ?? "Additional-interest notice copies could not be generated.");
                detail.AdditionalInterestCopyCount = copies.Value;
                await Db.SaveChangesAsync();
            }
        }

        await Db.Entry(transaction).Reference(t => t.ProcessedBy).LoadAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(transaction));
    }

    public async Task<Result<PolicyDto>> CompleteCancellationAsync(
        Guid policyId,
        Guid transactionId,
        CompleteCancellationDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.CancellationDetail)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can complete a cancellation.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "completing a cancellation");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyDto>.Failure("TRANSACTION_NOT_FOUND", "Cancellation transaction not found.");
        if (transaction.TransactionType != TransactionType.Cancellation)
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_TYPE", "Only cancellation transactions can be completed here.");
        if (transaction.Status is not (PolicyTransactionStatus.NoticeSent or PolicyTransactionStatus.PendingEffectiveDate or PolicyTransactionStatus.Issued))
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_STATUS", "Only noticed cancellation transactions can be completed.");
        if (transaction.CancellationDetail == null)
            return Result<PolicyDto>.Failure("CANCELLATION_DETAIL_REQUIRED", "Cancellation notice detail is required before completing cancellation.");
        if (dto.CompletedDate < transaction.CancellationDetail.CancellationEffectiveDate)
            return Result<PolicyDto>.Failure("CANCELLATION_NOT_EFFECTIVE", "Cancellation cannot be completed before the effective cancellation date.");
        if (transaction.CancellationDetail.MailedDate == null)
            return Result<PolicyDto>.Failure("PROOF_OF_MAILING_REQUIRED", "Record proof of mailing for the cancellation notice before completing the cancellation.");

        var cancellationDate = transaction.CancellationDetail.CancellationEffectiveDate;
        var calculation = await CalculateReturnPremiumAsync(policy, cancellationDate, dto.ReturnPremiumMethod);
        if (!calculation.IsSuccess)
            return Result<PolicyDto>.Failure(calculation.ErrorCode!, calculation.ErrorMessage!);
        var calc = calculation.Value!;
        var returnPremium = calc.ReturnPremium;
        string? overrideNote = null;
        if (dto.ReturnPremiumOverride.HasValue && dto.ReturnPremiumOverride.Value != calc.ReturnPremium)
        {
            if (string.IsNullOrWhiteSpace(dto.OverrideReason))
                return Result<PolicyDto>.Failure("OVERRIDE_REASON_REQUIRED", "Give a reason when overriding the calculated return premium.");
            if (dto.ReturnPremiumOverride.Value > 0 || -dto.ReturnPremiumOverride.Value > calc.WrittenPremium)
                return Result<PolicyDto>.Failure("INVALID_RETURN_PREMIUM", "The return premium must be zero or negative and no more than the written premium.");
            returnPremium = Math.Round(dto.ReturnPremiumOverride.Value, 2);
            overrideNote = $"Return premium override: {dto.OverrideReason.Trim()} (calculated {calc.ReturnPremium:C0})";

            // Only an overridden return needs underwriting authority; calculated pro-rata,
            // short-rate and flat returns do not (business rule, 2026-12-16).
            var authorityGate = await EnsureReturnPremiumOverrideAuthorityAsync(
                policy, transaction, calc, returnPremium, dto.OverrideReason.Trim(), access.UserId, currentUserPermissions ?? Array.Empty<string>());
            if (!authorityGate.IsSuccess)
                return Result<PolicyDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);
        }

        await using var dbTransaction = await db.Database.BeginTransactionAsync();

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        var premiumBefore = policy.TotalPremium;
        policy.Status = PolicyStatus.Cancelled;
        policy.CancelledDate = cancellationDate;
        policy.TotalPremium += returnPremium;
        policy.PremiumAmount += returnPremium;
        policy.UpdatedAt = DateTime.UtcNow;
        transaction.PremiumBefore = premiumBefore;
        transaction.PremiumChange = returnPremium;
        transaction.NewTotalPremium = policy.TotalPremium;
        transaction.PremiumAfter = policy.TotalPremium;
        transaction.PremiumCalculationMethod = calc.Method;
        transaction.PremiumCalculationJson = JsonSerializer.Serialize(new
        {
            Calculation = calc,
            BookedReturnPremium = returnPremium,
            OverrideReason = overrideNote == null ? null : dto.OverrideReason!.Trim(),
        });
        transaction.EffectiveDate = transaction.CancellationDetail.CancellationEffectiveDate;
        transaction.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? transaction.Notes : dto.Notes.Trim();
        if (overrideNote != null)
            transaction.Notes = string.IsNullOrWhiteSpace(transaction.Notes) ? overrideNote : $"{transaction.Notes}\n{overrideNote}";
        transaction.ProcessedById = access.UserId;
        transaction.ProcessedAt = DateTime.UtcNow;

        var transition = await _transactionLifecycle.TransitionAsync(
            transaction,
            PolicyTransactionStatus.Completed,
            access.UserId,
            string.IsNullOrWhiteSpace(dto.Notes) ? "Cancellation completed." : dto.Notes.Trim());
        if (!transition.IsSuccess)
            return Result<PolicyDto>.Failure(transition.ErrorCode ?? "CANCELLATION_COMPLETION_FAILED", transition.ErrorMessage ?? "Cancellation could not be completed.");

        var cancellationVersion = await _policyVersions.CreateVersionAsync(policy, transaction, priorVersion, access.UserId);
        var booking = await BookPremiumChangeInvoiceAsync(
            policy, transaction, cancellationVersion.Id, "Cancellation", calc.Method == ReturnPremiumMethods.Flat, access.UserId);
        if (!booking.IsSuccess)
            return Result<PolicyDto>.Failure(booking.ErrorCode!, booking.ErrorMessage!);
        await dbTransaction.CommitAsync();

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<ReturnPremiumPreviewDto>> GetReturnPremiumPreviewAsync(
        Guid policyId, Guid transactionId, string? method, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Transactions).ThenInclude(t => t.CancellationDetail)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<ReturnPremiumPreviewDto>.Failure("NOT_FOUND", "Policy not found.");
        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null || transaction.TransactionType != TransactionType.Cancellation)
            return Result<ReturnPremiumPreviewDto>.Failure("NOT_FOUND", "Cancellation transaction not found.");

        var cancellationDate = transaction.CancellationDetail?.CancellationEffectiveDate ?? transaction.EffectiveDate;
        var calculation = await CalculateReturnPremiumAsync(policy, cancellationDate, method);
        if (!calculation.IsSuccess)
            return Result<ReturnPremiumPreviewDto>.Failure(calculation.ErrorCode!, calculation.ErrorMessage!);
        var c = calculation.Value!;
        return Result<ReturnPremiumPreviewDto>.Success(new ReturnPremiumPreviewDto
        {
            PolicyId = policy.Id,
            TransactionId = transaction.Id,
            Method = c.Method,
            TermEffectiveDate = c.TermEffectiveDate,
            TermExpirationDate = c.TermExpirationDate,
            CancellationDate = c.CancellationDate,
            TermDays = c.TermDays,
            UnexpiredDays = c.UnexpiredDays,
            WrittenPremium = c.WrittenPremium,
            ProRataUnearnedPremium = c.ProRataUnearnedPremium,
            ShortRatePenalty = c.ShortRatePenalty,
            MinimumEarnedPremiumPercent = c.MinimumEarnedPremiumPercent,
            MinimumEarnedPremium = c.MinimumEarnedPremium,
            EarnedPremium = c.EarnedPremium,
            ReturnPremium = c.ReturnPremium,
        });
    }

    public async Task<Result<ReinstatementPreviewDto>> GetReinstatementPreviewAsync(Guid policyId, DateOnly reinstatedDate, UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Transactions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<ReinstatementPreviewDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Cancelled || !policy.CancelledDate.HasValue)
            return Result<ReinstatementPreviewDto>.Failure("INVALID_STATUS", "Only cancelled policies can be reinstated.");
        if (reinstatedDate != policy.CancelledDate.Value)
            return Result<ReinstatementPreviewDto>.Failure("REINSTATEMENT_DATE_MUST_MATCH_CANCELLATION",
                $"A reinstatement must be effective on the cancellation date ({policy.CancelledDate.Value:MM/dd/yyyy}). To restart cover later, use Rewrite for a new term.");

        var cancellation = FindBookedCancellation(policy);
        var charge = ReturnPremiumCalculator.CalculateReinstatement(
            policy.CancelledDate.Value, reinstatedDate, policy.ExpirationDate, cancellation?.PremiumChange ?? 0m);
        return Result<ReinstatementPreviewDto>.Success(new ReinstatementPreviewDto
        {
            PolicyId = policy.Id,
            CancellationTransactionId = cancellation?.Id,
            CancellationDate = charge.CancellationDate,
            ReinstatementDate = charge.ReinstatementDate,
            LapseDays = charge.LapseDays,
            CancellationReturnPremium = charge.CancellationReturnPremium,
            ReinstatementPremium = charge.ReinstatementPremium,
        });
    }

    /// <summary>
    /// Withdraws a cancellation that has been noticed but not completed (e.g. the overdue premium was paid).
    /// The transaction is voided with the reason recorded in its status history; the policy is unchanged.
    /// </summary>
    public async Task<Result<PolicyDto>> RescindCancellationNoticeAsync(
        Guid policyId,
        Guid transactionId,
        RescindCancellationNoticeDto dto,
        UserAccessScope access)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return Result<PolicyDto>.Failure("REASON_REQUIRED", "A reason is required to rescind a cancellation notice.");

        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only a cancellation notice on an active policy can be rescinded.");

        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyDto>.Failure("TRANSACTION_NOT_FOUND", "Cancellation transaction not found.");
        if (transaction.TransactionType != TransactionType.Cancellation)
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_TYPE", "Only cancellation notices can be rescinded here.");
        if (transaction.Status is not (PolicyTransactionStatus.NoticePending or PolicyTransactionStatus.NoticeSent or PolicyTransactionStatus.PendingEffectiveDate))
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_STATUS", "Only a cancellation that has not been completed can be rescinded.");

        var reason = dto.Reason.Trim();
        transaction.Notes = string.IsNullOrWhiteSpace(transaction.Notes)
            ? $"Notice rescinded: {reason}"
            : $"{transaction.Notes}\nNotice rescinded: {reason}";
        transaction.ProcessedById = access.UserId;
        transaction.ProcessedAt = DateTime.UtcNow;

        var transition = await _transactionLifecycle.TransitionAsync(
            transaction,
            PolicyTransactionStatus.Voided,
            access.UserId,
            $"Cancellation notice rescinded: {reason}");
        if (!transition.IsSuccess)
            return Result<PolicyDto>.Failure(transition.ErrorCode ?? "RESCIND_FAILED", transition.ErrorMessage ?? "Cancellation notice could not be rescinded.");

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyDto>> ReinstateAsync(
        Guid policyId,
        ReinstatePolicyDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.ReinstatementDetail)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Cancelled)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only cancelled policies can be reinstated.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "reinstating this policy");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return Result<PolicyDto>.Failure("REASON_REQUIRED", "Reinstatement reason is required.");
        if (dto.ReinstatedDate < policy.EffectiveDate || dto.ReinstatedDate > policy.ExpirationDate)
            return Result<PolicyDto>.Failure("INVALID_DATE", "Reinstatement date must be within the policy term.");
        // A reinstatement restores cover back to the cancellation date with no gap; restarting
        // cover later is a rewrite onto a new term (business rule, 2026-12-16).
        if (policy.CancelledDate.HasValue && dto.ReinstatedDate != policy.CancelledDate.Value)
            return Result<PolicyDto>.Failure("REINSTATEMENT_DATE_MUST_MATCH_CANCELLATION",
                $"A reinstatement must be effective on the cancellation date ({policy.CancelledDate.Value:MM/dd/yyyy}). To restart cover later, use Rewrite for a new term.");
        // Only a reinstatement made after the latest cancellation blocks this one: a policy that was
        // cancelled, reinstated and cancelled again can be reinstated again.
        var latestCancellation = FindBookedCancellation(policy);
        if (policy.Transactions.Any(t => t.TransactionType == TransactionType.Reinstatement
            && t.Status is not (PolicyTransactionStatus.Declined or PolicyTransactionStatus.Withdrawn or PolicyTransactionStatus.Voided)
            && !t.IsDeleted
            && (latestCancellation == null || t.ProcessedAt > latestCancellation.ProcessedAt)))
            return Result<PolicyDto>.Failure("REINSTATEMENT_ALREADY_EXISTS", "This policy already has an active reinstatement transaction.");
        var authorityGate = await EnsureReinstatementAuthorityAsync(policy, dto, access.UserId, currentUserPermissions ?? Array.Empty<string>());
        if (!authorityGate.IsSuccess)
            return Result<PolicyDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);

        await using var dbTransaction = await db.Database.BeginTransactionAsync();

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        var premiumBefore = policy.TotalPremium;
        // Accounting mirror of the cancellation's return premium (WS11).
        var bookedCancellation = latestCancellation;
        var reinstatementCharge = ReturnPremiumCalculator.CalculateReinstatement(
            policy.CancelledDate ?? dto.ReinstatedDate,
            dto.ReinstatedDate,
            policy.ExpirationDate,
            bookedCancellation?.PremiumChange ?? 0m);
        policy.Status = PolicyStatus.Active;
        policy.CancelledDate = null;
        policy.TotalPremium += reinstatementCharge.ReinstatementPremium;
        policy.PremiumAmount += reinstatementCharge.ReinstatementPremium;
        policy.UpdatedAt = DateTime.UtcNow;

        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.Reinstatement,
            Status = PolicyTransactionStatus.Issued,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = dto.ReinstatedDate,
            SourceQuoteId = policy.BoundQuoteId,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            IssuedById = access.UserId,
            IssuedAt = DateTime.UtcNow,
            ReasonText = dto.Reason.Trim(),
            PremiumCalculationMethod = "Reinstatement",
            PremiumCalculationJson = JsonSerializer.Serialize(new
            {
                CancellationTransactionId = bookedCancellation?.Id,
                Calculation = reinstatementCharge,
            }),
            PremiumBefore = premiumBefore,
            PremiumChange = reinstatementCharge.ReinstatementPremium,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
            Notes = dto.Notes,
        };
        var detail = new PolicyReinstatementDetail
        {
            PolicyTransaction = transaction,
            ReinstatementEffectiveDate = dto.ReinstatedDate,
            Reason = dto.Reason.Trim(),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
        };
        transaction.ReinstatementDetail = detail;

        db.Set<PolicyTransaction>().Add(transaction);
        db.Set<PolicyReinstatementDetail>().Add(detail);
        await db.SaveChangesAsync();
        var reinstatementVersion = await _policyVersions.CreateVersionAsync(policy, transaction, priorVersion, access.UserId);
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Reinstatement transaction issued.");
        var booking = await BookPremiumChangeInvoiceAsync(policy, transaction, reinstatementVersion.Id, "Reinstatement", false, access.UserId);
        if (!booking.IsSuccess)
            return Result<PolicyDto>.Failure(booking.ErrorCode!, booking.ErrorMessage!);
        // The reinstatement re-charge mirrors the cancellation's return, so its credit note is
        // applied to the new invoice straight away (no cash moves either way).
        if (booking.Value is long reinstatementInvoiceId && bookedCancellation != null)
        {
            var offset = await _invoicing.ApplyCreditNotesAsync(bookedCancellation.Id, reinstatementInvoiceId,
                $"Reinstatement {transaction.TransactionNumber}", access.UserId);
            if (!offset.IsSuccess)
                return Result<PolicyDto>.Failure(offset.ErrorCode!, offset.ErrorMessage!);
        }
        await dbTransaction.CommitAsync();

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyTransactionDto>> StartRewriteAsync(Guid policyId, StartRewritePolicyDto dto, UserAccessScope access)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyTransactionDto>.Failure("INVALID_STATUS", "Only active policies can be rewritten.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "starting a rewrite");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return Result<PolicyTransactionDto>.Failure("REASON_REQUIRED", "Rewrite reason is required.");
        if (dto.EffectiveDate < policy.EffectiveDate || dto.EffectiveDate > policy.ExpirationDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Rewrite effective date must be within the policy term.");

        var expirationDate = dto.ExpirationDate ?? policy.ExpirationDate;
        if (expirationDate <= dto.EffectiveDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Rewrite expiration date must be after the effective date.");
        if (policy.Transactions.Any(t => t.TransactionType == TransactionType.Rewrite
            && t.Status is not (PolicyTransactionStatus.Declined or PolicyTransactionStatus.Withdrawn or PolicyTransactionStatus.Voided)
            && !t.IsDeleted))
            return Result<PolicyTransactionDto>.Failure("REWRITE_ALREADY_EXISTS", "This policy already has an active rewrite transaction.");

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        var quoteService = (IQuoteService)_sp.GetService(typeof(IQuoteService))!;
        var rewriteQuote = await quoteService.CreateAsync(new QuoteCreateDto
        {
            SubmissionId = policy.SubmissionId,
            CarrierId = policy.CarrierId,
            LineOfBusiness = policy.LineOfBusiness,
            EffectiveDate = dto.EffectiveDate,
            ExpirationDate = expirationDate,
            PremiumAmount = policy.PremiumAmount,
            TaxesAndFees = policy.TaxesAndFees,
            CompanyId = policy.BoundQuote?.CompanyId,
            ProducerId = policy.BoundQuote?.ProducerId,
            IsFilingState = policy.BoundQuote?.IsFilingState ?? false,
            CoverageDescription = policy.BoundQuote?.CoverageDescription,
            Deductible = policy.BoundQuote?.Deductible,
            Limit = policy.BoundQuote?.Limit,
            UninsuredMotoristLimit = policy.BoundQuote?.UninsuredMotoristLimit,
            MedicalPaymentsLimit = policy.BoundQuote?.MedicalPaymentsLimit,
        }, access.UserId, access);
        if (!rewriteQuote.IsSuccess || rewriteQuote.Value == null)
            return Result<PolicyTransactionDto>.Failure(rewriteQuote.ErrorCode ?? "REWRITE_QUOTE_FAILED", rewriteQuote.ErrorMessage ?? "Rewrite quote could not be created.");

        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.Rewrite,
            Status = PolicyTransactionStatus.Submitted,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = dto.EffectiveDate,
            ExpirationDate = expirationDate,
            SourceQuoteId = policy.BoundQuoteId,
            RenewalQuoteId = rewriteQuote.Value.Id,
            PriorPolicyId = policy.Id,
            PriorPolicyVersionId = priorVersion.Id,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            ReasonText = dto.Reason.Trim(),
            PremiumBefore = policy.TotalPremium,
            PremiumChange = 0m,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
        };
        var detail = new PolicyRewriteDetail
        {
            PolicyTransaction = transaction,
            SourcePolicyId = policy.Id,
            SourcePolicyVersionId = priorVersion.Id,
            ReplacementQuoteId = rewriteQuote.Value.Id,
            Reason = dto.Reason.Trim(),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
        };
        transaction.RewriteDetail = detail;

        db.Set<PolicyTransaction>().Add(transaction);
        db.Set<PolicyRewriteDetail>().Add(detail);
        await db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Rewrite transaction submitted.");
        await db.Entry(transaction).Reference(t => t.ProcessedBy).LoadAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(transaction));
    }

    public async Task<Result<PolicyDto>> CompleteRewriteAsync(
        Guid policyId,
        Guid transactionId,
        CompleteRewritePolicyDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.RewriteDetail)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can complete a rewrite.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "completing a rewrite");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyDto>.Failure("TRANSACTION_NOT_FOUND", "Rewrite transaction not found.");
        if (transaction.TransactionType != TransactionType.Rewrite)
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_TYPE", "Only rewrite transactions can be completed here.");
        if (transaction.Status is not (PolicyTransactionStatus.Submitted or PolicyTransactionStatus.InReview or PolicyTransactionStatus.Approved or PolicyTransactionStatus.Quoted or PolicyTransactionStatus.Accepted or PolicyTransactionStatus.Bound or PolicyTransactionStatus.Issued))
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_STATUS", "Only active rewrite transactions can be completed.");
        if (transaction.RewriteDetail == null)
            return Result<PolicyDto>.Failure("REWRITE_DETAIL_REQUIRED", "Rewrite detail is required before completing rewrite.");
        if (dto.CompletedDate < transaction.EffectiveDate)
            return Result<PolicyDto>.Failure("REWRITE_NOT_EFFECTIVE", "Rewrite cannot be completed before the rewrite effective date.");

        var replacementPolicy = await db.Set<Policy>()
            .Include(p => p.BoundQuote)
            .Where(p => p.BoundQuoteId == transaction.RewriteDetail.ReplacementQuoteId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (replacementPolicy == null)
            return Result<PolicyDto>.Failure("REPLACEMENT_POLICY_REQUIRED", "Bind the replacement quote before completing the rewrite.");
        if (replacementPolicy.Status != PolicyStatus.Active || replacementPolicy.BoundQuote?.Status != QuoteStatus.Bound)
            return Result<PolicyDto>.Failure("REPLACEMENT_POLICY_NOT_ACTIVE", "Replacement policy must be active and bound before completing the rewrite.");
        if (replacementPolicy.Id == policy.Id)
            return Result<PolicyDto>.Failure("INVALID_REPLACEMENT_POLICY", "Replacement policy cannot be the source policy.");
        var authorityGate = await EnsureRewriteCompletionAuthorityAsync(policy, transaction, replacementPolicy, dto, access.UserId, currentUserPermissions ?? Array.Empty<string>());
        if (!authorityGate.IsSuccess)
            return Result<PolicyDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);

        await using var dbTransaction = await db.Database.BeginTransactionAsync();

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        policy.Status = PolicyStatus.Renewed;
        policy.UpdatedAt = DateTime.UtcNow;
        transaction.RewriteDetail.ReplacementPolicyId = replacementPolicy.Id;
        transaction.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? transaction.Notes : dto.Notes.Trim();
        transaction.ProcessedById = access.UserId;
        transaction.ProcessedAt = DateTime.UtcNow;

        if (transaction.Status != PolicyTransactionStatus.Issued)
        {
            var issueTransition = await _transactionLifecycle.TransitionAsync(
                transaction,
                PolicyTransactionStatus.Issued,
                access.UserId,
                "Rewrite replacement policy bound.");
            if (!issueTransition.IsSuccess)
                return Result<PolicyDto>.Failure(issueTransition.ErrorCode ?? "REWRITE_ISSUE_FAILED", issueTransition.ErrorMessage ?? "Rewrite could not be issued.");
        }

        var transition = await _transactionLifecycle.TransitionAsync(
            transaction,
            PolicyTransactionStatus.Completed,
            access.UserId,
            string.IsNullOrWhiteSpace(dto.Notes) ? "Rewrite completed." : dto.Notes.Trim());
        if (!transition.IsSuccess)
            return Result<PolicyDto>.Failure(transition.ErrorCode ?? "REWRITE_COMPLETION_FAILED", transition.ErrorMessage ?? "Rewrite could not be completed.");

        await _policyVersions.CreateVersionAsync(policy, transaction, priorVersion, access.UserId);
        await dbTransaction.CommitAsync();

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyTransactionDto>> MarkForNonRenewalAsync(
        Guid policyId,
        MarkNonRenewalDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyTransactionDto>.Failure("INVALID_STATUS", "Only active policies can be marked for non-renewal.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "marking this policy for non-renewal");
        if (!postBindGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return Result<PolicyTransactionDto>.Failure("REASON_REQUIRED", "Non-renewal reason is required.");
        if (dto.NonRenewedDate < policy.EffectiveDate || dto.NonRenewedDate > policy.ExpirationDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_DATE", "Non-renewal date must be within the policy term.");
        if (policy.Transactions.Any(t => t.TransactionType == TransactionType.NonRenewal
            && t.Status is not (PolicyTransactionStatus.Declined or PolicyTransactionStatus.Withdrawn or PolicyTransactionStatus.Voided)
            && !t.IsDeleted))
            return Result<PolicyTransactionDto>.Failure("NON_RENEWAL_ALREADY_EXISTS", "This policy already has an active non-renewal transaction.");

        var authorityGate = await EnsureNonRenewalMarkAuthorityAsync(policy, dto, access.UserId, currentUserPermissions ?? Array.Empty<string>());
        if (!authorityGate.IsSuccess)
            return Result<PolicyTransactionDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);

        var transaction = new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.NonRenewal,
            Status = PolicyTransactionStatus.NoticePending,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            EffectiveDate = dto.NonRenewedDate,
            SourceQuoteId = policy.BoundQuoteId,
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
            ReasonText = dto.Reason.Trim(),
            PremiumBefore = policy.TotalPremium,
            PremiumChange = 0m,
            NewTotalPremium = policy.TotalPremium,
            PremiumAfter = policy.TotalPremium,
            ProcessedById = access.UserId,
            ProcessedAt = DateTime.UtcNow,
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
        };

        db.Set<PolicyTransaction>().Add(transaction);
        await CreateNonRenewalNoticeTaskAsync(policy, transaction);
        await db.SaveChangesAsync();
        await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Policy marked for non-renewal; notice task created.");
        await db.Entry(transaction).Reference(t => t.ProcessedBy).LoadAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(transaction));
    }

    public async Task<Result<PolicyDto>> NonRenewAsync(
        Guid policyId,
        NonRenewPolicyDto dto,
        UserAccessScope access,
        IReadOnlyCollection<string>? currentUserPermissions = null)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can be non-renewed.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "issuing a non-renewal notice");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        if (dto.NoticeRequirementDays <= 0)
            return Result<PolicyDto>.Failure("INVALID_NOTICE_DAYS", "Notice requirement days must be greater than zero.");
        if (dto.MailingDays < 0)
            return Result<PolicyDto>.Failure("INVALID_MAILING_DAYS", "Mailing days cannot be negative.");
        if (dto.NonRenewedDate < policy.EffectiveDate || dto.NonRenewedDate > policy.ExpirationDate)
            return Result<PolicyDto>.Failure("INVALID_DATE", "Non-renewal date must be within the policy term.");
        if (dto.ComplianceChecklist.Any(i => !i.IsCompleted))
            return Result<PolicyDto>.Failure("COMPLIANCE_REVIEW_REQUIRED", "Complete the non-renewal compliance checklist before issuing notice.");
        var nonRenewalRule = await ResolveNoticeRuleAsync(policy, NoticeRuleType.NonRenewal, null, dto.NoticeMailingDate);
        if (!nonRenewalRule.IsSuccess)
            return Result<PolicyDto>.Failure(nonRenewalRule.ErrorCode!, nonRenewalRule.ErrorMessage!);
        var nonRenewalDaysProblem = NoticeRequirementRuleResolver.CheckDays(nonRenewalRule.Value!, dto.NoticeRequirementDays, dto.MailingDays);
        if (nonRenewalDaysProblem is not null)
            return Result<PolicyDto>.Failure("NOTICE_BELOW_STATUTORY_MINIMUM", nonRenewalDaysProblem);
        var authorityGate = await EnsureNonRenewalNoticeAuthorityAsync(policy, dto, access.UserId, currentUserPermissions ?? Array.Empty<string>());
        if (!authorityGate.IsSuccess)
            return Result<PolicyDto>.Failure(authorityGate.ErrorCode!, authorityGate.ErrorMessage!);

        var state = NormalizeState(policy.Submission?.Insured?.State);
        var legalRequirementIds = dto.LegalRequirementSectionIds
            .Concat(dto.ComplianceChecklist.SelectMany(i => i.RequirementSectionIds))
            .Distinct()
            .ToArray();
        IReadOnlyList<LegalRequirementSection> legalRequirements = legalRequirementIds.Length == 0
            ? []
            : await GetRequirementQuery(state, "NonRenewal")
                .Where(r => legalRequirementIds.Contains(r.Id))
                .ToListAsync();

        var transaction = policy.Transactions.FirstOrDefault(t => t.TransactionType == TransactionType.NonRenewal
            && t.Status == PolicyTransactionStatus.NoticePending
            && !t.IsDeleted);
        var isMarkedTransaction = transaction != null;
        transaction ??= new PolicyTransaction
        {
            PolicyId = policy.Id,
            Policy = policy,
            TransactionType = TransactionType.NonRenewal,
            Status = PolicyTransactionStatus.NoticeSent,
            TransactionNumber = await GenerateTransactionNumberAsync(),
            RequestedById = access.UserId,
            RequestedAt = DateTime.UtcNow,
        };

        transaction.EffectiveDate = dto.NonRenewedDate;
        transaction.SourceQuoteId = policy.BoundQuoteId;
        transaction.ReasonText = dto.Reason?.Trim() ?? transaction.ReasonText;
        transaction.PremiumBefore = policy.TotalPremium;
        transaction.PremiumChange = 0m;
        transaction.NewTotalPremium = policy.TotalPremium;
        transaction.PremiumAfter = policy.TotalPremium;
        transaction.ProcessedById = access.UserId;
        transaction.ProcessedAt = DateTime.UtcNow;
        transaction.Notes = dto.Reason ?? transaction.Notes;

        var detail = new PolicyNonRenewalDetail
        {
            PolicyTransaction = transaction,
            Reason = dto.Reason?.Trim() ?? string.Empty,
            NoticeMailingDate = dto.NoticeMailingDate,
            NoticeRequirementDays = dto.NoticeRequirementDays,
            MailingDays = dto.MailingDays,
            NonRenewalEffectiveDate = dto.NonRenewedDate,
            Method = string.IsNullOrWhiteSpace(dto.Method) ? "Written Notice" : dto.Method.Trim(),
            NoticeTemplateId = dto.NoticeTemplateId,
        };
        transaction.NonRenewalDetail = detail;
        if (!isMarkedTransaction)
            Db.Set<PolicyTransaction>().Add(transaction);
        Db.Set<PolicyNonRenewalDetail>().Add(detail);
        if (dto.ComplianceChecklist.Count > 0)
        {
            Db.Set<PolicyTransactionComplianceChecklist>().Add(BuildComplianceChecklist(
                transaction,
                dto.ComplianceChecklist,
                legalRequirements,
                access.UserId));
        }
        await Db.SaveChangesAsync();
        if (isMarkedTransaction)
        {
            var transition = await _transactionLifecycle.TransitionAsync(transaction, PolicyTransactionStatus.NoticeSent, access.UserId, "Non-renewal notice issued.");
            if (!transition.IsSuccess)
                return Result<PolicyDto>.Failure(transition.ErrorCode ?? "NON_RENEWAL_NOTICE_FAILED", transition.ErrorMessage ?? "Non-renewal notice could not be issued.");
        }
        else
        {
            await _transactionLifecycle.RecordCreatedAsync(transaction, access.UserId, "Non-renewal notice issued.");
        }

        var noticeTemplateId = dto.NoticeTemplateId ?? await ResolveDefaultNonRenewalNoticeTemplateIdAsync();
        if (noticeTemplateId.HasValue)
        {
            var documents = (IDocumentGenerationService?)_sp.GetService(typeof(IDocumentGenerationService));
            if (documents != null)
            {
                var documentResult = await documents.GenerateForPolicyTransactionAsync(
                    noticeTemplateId.Value,
                    policy.Id,
                    transaction.Id,
                    DocumentType.CancellationNonRenewal,
                    access.UserId);
                if (!documentResult.IsSuccess)
                    return Result<PolicyDto>.Failure(documentResult.ErrorCode ?? "NOTICE_GENERATION_FAILED", documentResult.ErrorMessage ?? "Non-renewal notice could not be generated.");
            }
        }

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<PolicyDto>> CompleteNonRenewalAsync(Guid policyId, Guid transactionId, CompleteNonRenewalDto dto, UserAccessScope access)
    {
        var db = Db;
        var policy = await db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Include(p => p.Carrier)
            .Include(p => p.BoundQuote)
            .Include(p => p.Transactions).ThenInclude(t => t.ProcessedBy)
            .Include(p => p.Transactions).ThenInclude(t => t.NonRenewalDetail)
            .Include(p => p.Versions)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyDto>.Failure("NOT_FOUND", "Policy not found.");
        if (policy.Status != PolicyStatus.Active)
            return Result<PolicyDto>.Failure("INVALID_STATUS", "Only active policies can complete a non-renewal.");
        var postBindGate = await EnsurePostBindRequirementsCompleteAsync(policy.BoundQuoteId, "completing a non-renewal");
        if (!postBindGate.IsSuccess)
            return Result<PolicyDto>.Failure(postBindGate.ErrorCode!, postBindGate.ErrorMessage!);

        var transaction = policy.Transactions.FirstOrDefault(t => t.Id == transactionId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyDto>.Failure("TRANSACTION_NOT_FOUND", "Non-renewal transaction not found.");
        if (transaction.TransactionType != TransactionType.NonRenewal)
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_TYPE", "Only non-renewal transactions can be completed here.");
        if (transaction.Status is not (PolicyTransactionStatus.NoticeSent or PolicyTransactionStatus.PendingEffectiveDate or PolicyTransactionStatus.Issued))
            return Result<PolicyDto>.Failure("INVALID_TRANSACTION_STATUS", "Only noticed non-renewal transactions can be completed.");
        if (transaction.NonRenewalDetail == null)
            return Result<PolicyDto>.Failure("NON_RENEWAL_DETAIL_REQUIRED", "Non-renewal notice detail is required before completing non-renewal.");
        if (dto.CompletedDate < transaction.NonRenewalDetail.NonRenewalEffectiveDate)
            return Result<PolicyDto>.Failure("NON_RENEWAL_NOT_EFFECTIVE", "Non-renewal cannot be completed before the effective non-renewal date.");

        await using var dbTransaction = await db.Database.BeginTransactionAsync();

        var priorVersion = await _policyVersions.EnsureCurrentVersionAsync(policy, access.UserId);
        policy.Status = PolicyStatus.NonRenewed;
        policy.NonRenewedDate = transaction.NonRenewalDetail.NonRenewalEffectiveDate;
        policy.UpdatedAt = DateTime.UtcNow;
        transaction.EffectiveDate = transaction.NonRenewalDetail.NonRenewalEffectiveDate;
        transaction.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? transaction.Notes : dto.Notes.Trim();
        transaction.ProcessedById = access.UserId;
        transaction.ProcessedAt = DateTime.UtcNow;

        var transition = await _transactionLifecycle.TransitionAsync(
            transaction,
            PolicyTransactionStatus.Completed,
            access.UserId,
            string.IsNullOrWhiteSpace(dto.Notes) ? "Non-renewal completed." : dto.Notes.Trim());
        if (!transition.IsSuccess)
            return Result<PolicyDto>.Failure(transition.ErrorCode ?? "NON_RENEWAL_COMPLETION_FAILED", transition.ErrorMessage ?? "Non-renewal could not be completed.");

        await _policyVersions.CreateVersionAsync(policy, transaction, priorVersion, access.UserId);
        await dbTransaction.CommitAsync();

        return Result<PolicyDto>.Success(MapToDto(policy));
    }

    public async Task<Result<LegalComplianceGuidanceDto>> GetCancellationGuidanceAsync(Guid policyId, UserAccessScope access)
    {
        return await GetLegalGuidanceAsync(policyId, access, "Cancellation");
    }

    public async Task<Result<LegalComplianceGuidanceDto>> GetNonRenewalGuidanceAsync(Guid policyId, UserAccessScope access)
    {
        return await GetLegalGuidanceAsync(policyId, access, "NonRenewal");
    }

    private async Task<Result<LegalComplianceGuidanceDto>> GetLegalGuidanceAsync(Guid policyId, UserAccessScope access, string action)
    {
        var policy = await Db.Set<Policy>()
            .Include(p => p.Submission).ThenInclude(s => s.Insured)
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<LegalComplianceGuidanceDto>.Failure("NOT_FOUND", "Policy not found.");

        var state = NormalizeState(policy.Submission?.Insured?.State);
        if (string.IsNullOrWhiteSpace(state))
            return Result<LegalComplianceGuidanceDto>.Failure("STATE_REQUIRED", "Insured state is required for legal guidance.");

        var rows = await GetRequirementQuery(state, action)
            .Select(r => new LegalComplianceRequirementDto
            {
                Id = r.Id,
                Category = r.Category,
                Topic = r.Topic,
                RequirementText = r.RequirementText,
                Citations = r.Citations,
                LastVerifiedAt = r.LastVerifiedAt
            })
            .ToListAsync();

        return Result<LegalComplianceGuidanceDto>.Success(new LegalComplianceGuidanceDto
        {
            State = state,
            LineOfBusiness = policy.LineOfBusiness.ToString(),
            Action = action,
            Requirements = rows,
            NoticeRequirements = rows.Where(r => r.Category == "NOTICE REQUIREMENTS").ToList(),
            ReasonRequirements = rows.Where(r => r.Category == "REASONS").ToList(),
            ProofOfNoticeRequirements = rows.Where(r => ContainsAny(r.Topic, "Proof")).ToList(),
            LienholderRequirements = rows.Where(r => ContainsAny(r.Topic, "Lienholder", "Mortgagee")).ToList(),
            StateAuthorityRequirements = rows.Where(r =>
                ContainsAny(r.Topic, "State Authority") ||
                ContainsAny(r.RequirementText, "Department", "DMV", "Motor Vehicle")).ToList(),
            ReturnPremiumRequirements = rows.Where(r =>
                ContainsAny(r.Topic, "Return of Unearned Premium") ||
                ContainsAny(r.RequirementText, "unearned premium")).ToList()
        });
    }

    private IQueryable<LegalRequirementSection> GetCancellationRequirementQuery(string state)
    {
        return GetRequirementQuery(state, "Cancellation");
    }

    private IQueryable<LegalRequirementSection> GetRequirementQuery(string state, string action)
    {
        return Db.Set<LegalRequirementSection>()
            .Where(r => r.State == state && r.Action == action)
            .OrderBy(r => r.Category == "NOTICE REQUIREMENTS" ? 0 :
                          r.Category == "REASONS" ? 1 :
                          r.Category == "INSURER REQUIREMENTS" ? 2 : 3)
            .ThenBy(r => r.SortOrder);
    }

    /// <summary>
    /// Written premium for the term as posted to the ledger: one layer per non-voided invoice,
    /// starting on its transaction's effective date (new business / renewal / rewrite start on
    /// the policy effective date). Falls back to the policy premium for policies with no invoices.
    /// </summary>
    private async Task<List<PremiumLayer>> LoadPremiumLayersAsync(Policy policy)
    {
        var rows = await (
            from invoice in Db.Set<Invoice>()
            join txn in Db.Set<PolicyTransaction>() on invoice.PolicyTransactionId equals txn.Id
            where txn.PolicyId == policy.Id && !txn.IsDeleted && invoice.Status != "Voided"
            select new { txn.TransactionType, txn.EffectiveDate, invoice.GrossPremium }
        ).ToListAsync();

        if (rows.Count == 0)
            return [new PremiumLayer(policy.EffectiveDate, policy.PremiumAmount)];

        return rows
            .Select(r => new PremiumLayer(
                r.TransactionType is TransactionType.NewBusiness or TransactionType.Renewal or TransactionType.Rewrite
                    ? policy.EffectiveDate
                    : r.EffectiveDate,
                r.GrossPremium))
            .ToList();
    }

    private async Task<Result<ReturnPremiumCalculation>> CalculateReturnPremiumAsync(
        Policy policy, DateOnly cancellationDate, string? method)
    {
        var canonical = ReturnPremiumMethods.Normalize(method);
        if (canonical == null)
            return Result<ReturnPremiumCalculation>.Failure("INVALID_RETURN_PREMIUM_METHOD", "Return premium method must be ProRata, ShortRate or Flat.");

        // Minimum earned premium comes from the program / carrier / line-of-business setup,
        // not from staff at cancellation time.
        var minimumEarnedPremiumPercent = await Db.Set<ProgramCarrierLineOfBusiness>()
            .Where(l => l.ProgramCarrier.ProgramConfigurationId == policy.ProgramId
                && l.ProgramCarrier.CarrierId == policy.CarrierId
                && l.LineOfBusiness == policy.LineOfBusiness)
            .Select(l => l.MinimumEarnedPremiumPercent)
            .FirstOrDefaultAsync();

        var layers = await LoadPremiumLayersAsync(policy);
        return Result<ReturnPremiumCalculation>.Success(ReturnPremiumCalculator.Calculate(
            policy.EffectiveDate, policy.ExpirationDate, cancellationDate, layers, canonical, minimumEarnedPremiumPercent));
    }

    /// <summary>The cancellation whose return premium a reinstatement mirrors: the latest booked one.</summary>
    private static PolicyTransaction? FindBookedCancellation(Policy policy) =>
        policy.Transactions
            .Where(t => t.TransactionType == TransactionType.Cancellation
                && !t.IsDeleted
                && t.Status is PolicyTransactionStatus.Completed or PolicyTransactionStatus.Issued)
            .OrderByDescending(t => policy.CancelledDate.HasValue && t.EffectiveDate == policy.CancelledDate.Value)
            .ThenByDescending(t => t.ProcessedAt)
            .FirstOrDefault();

    /// <summary>
    /// Posts the invoice (or credit note, when negative) for a cancellation or reinstatement so
    /// the ledger, payables and the bordereaux all carry the premium change (WS11).
    /// </summary>
    private async Task<Result<long?>> BookPremiumChangeInvoiceAsync(
        Policy policy, PolicyTransaction transaction, Guid policyVersionId, string transactionType, bool isFlatCancellation, Guid userId)
    {
        if (transaction.PremiumChange == 0m)
            return Result<long?>.Success(null);

        var quote = policy.BoundQuote ?? await Db.Set<Quote>().FirstOrDefaultAsync(q => q.Id == policy.BoundQuoteId);
        var counts = await Db.Set<Submission>()
            .Where(s => s.Id == policy.SubmissionId)
            .Select(s => new
            {
                State = s.Insured != null ? s.Insured.State : null,
                Locations = s.Locations.Count(l => !l.IsDeleted),
                Vehicles = s.Vehicles.Count(v => !v.IsDeleted),
            })
            .FirstOrDefaultAsync();
        if (quote == null || counts == null)
            return Result<long?>.Failure("INVOICE_CONTEXT_MISSING", $"{transactionType} invoice context is missing.");

        var request = new CreateInvoiceRequest(
            EffectiveDate: transaction.EffectiveDate,
            GrossPremium: transaction.PremiumChange,
            StateCode: counts.State ?? "",
            IsEndorsement: false,
            IsFilingState: quote.IsFilingState,
            CarrierId: policy.CarrierId,
            CompanyId: quote.CompanyId,
            ProducerId: quote.ProducerId,
            LineOfBusiness: quote.LineOfBusiness.ToString(),
            City: null,
            LicenseType: null,
            LocationCount: Math.Max(1, counts.Locations),
            VehicleCount: Math.Max(1, counts.Vehicles),
            PolicyTransactionId: transaction.Id,
            PolicyVersionId: policyVersionId,
            ProgramConfigurationId: quote.ProgramId,
            TransactionType: transactionType,
            IsFlatCancellation: isFlatCancellation);
        var invoice = await _invoicing.BindAsync(request, userId);
        return invoice.IsSuccess
            ? Result<long?>.Success(invoice.Value!.Id)
            : Result<long?>.Failure(invoice.ErrorCode ?? "INVOICE_FAILED", invoice.ErrorMessage ?? $"{transactionType} invoice could not be created.");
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

    private async Task<Guid?> ResolveDefaultCancellationNoticeTemplateIdAsync()
    {
        return await Db.Set<DocumentTemplate>()
            .Where(t => !t.IsDeleted
                && t.IsActive
                && t.EntityType == TemplateEntityType.Policy
                && t.Kind != DocumentTemplateKind.Email
                && (EF.Functions.Like(t.Name, "%Cancellation%") || EF.Functions.Like(t.Name, "%Cancel%")))
            .OrderBy(t => t.Name)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync();
    }

    private async Task<Guid?> ResolveDefaultEndorsementTemplateIdAsync()
    {
        return await Db.Set<DocumentTemplate>()
            .Where(t => !t.IsDeleted
                && t.IsActive
                && t.EntityType == TemplateEntityType.Policy
                && t.Kind != DocumentTemplateKind.Email
                && (EF.Functions.Like(t.Name, "%Policy Change%") || EF.Functions.Like(t.Name, "%IL 12 01%")
                    || (EF.Functions.Like(t.Name, "%Endorsement%") && !EF.Functions.Like(t.Name, "%Schedule%"))))
            // Prefer the Policy Changes (IL 12 01) form over other "endorsement"-named templates.
            .OrderBy(t => EF.Functions.Like(t.Name, "%Policy Change%") || EF.Functions.Like(t.Name, "%IL 12 01%") ? 0 : 1)
            .ThenBy(t => t.Name)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync();
    }

    private async Task<Guid?> ResolveDefaultNonRenewalNoticeTemplateIdAsync()
    {
        return await Db.Set<DocumentTemplate>()
            .Where(t => !t.IsDeleted
                && t.IsActive
                && t.EntityType == TemplateEntityType.Policy
                && t.Kind != DocumentTemplateKind.Email
                && (EF.Functions.Like(t.Name, "%Non-Renewal%") || EF.Functions.Like(t.Name, "%NonRenewal%") || EF.Functions.Like(t.Name, "%Non-Renew%")))
            .OrderBy(t => t.Name)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync();
    }

    private async Task RecalculateSubmissionStatusAsync(Guid submissionId)
    {
        var submission = await Db.Set<Submission>()
            .Include(s => s.Quotes)
            .FirstOrDefaultAsync(s => s.Id == submissionId);

        if (submission == null)
            return;

        submission.Status = submission.Quotes.Any(q => !q.IsDeleted && q.Status == QuoteStatus.Bound)
            ? SubmissionStatus.Bound
            : SubmissionStatus.Quoted;
    }

    private static bool IsTestInsured(Policy policy)
    {
        var insured = policy.Submission?.Insured;
        if (insured == null)
            return false;

        var values = new[]
        {
            insured.DisplayName,
            insured.CompanyName,
            insured.FirstName,
            insured.LastName,
            insured.Email,
        };

        return values.Any(v => !string.IsNullOrWhiteSpace(v) && v.Contains("test", StringComparison.OrdinalIgnoreCase));
    }

    private static PolicyListItemDto MapToListItemDto(Policy p)
    {
        var renewal = p.RenewalSubmissions?
            .Where(s => !s.IsDeleted)
            .OrderByDescending(s => s.CreatedAt)
            .FirstOrDefault();

        return new()
        {
            Id = p.Id,
            PolicyNumber = p.PolicyNumber,
            SubmissionId = p.SubmissionId,
            InsuredName = p.Submission?.Insured?.DisplayName ?? "",
            CarrierName = p.Carrier?.Name ?? "",
            LineOfBusiness = p.LineOfBusiness,
            EffectiveDate = p.EffectiveDate,
            ExpirationDate = p.ExpirationDate,
            TotalPremium = p.TotalPremium,
            Status = p.Status,
            BoundDate = p.BoundDate,
            CreatedAt = p.CreatedAt,
            RenewalSubmissionId = renewal?.Id,
            RenewalSubmissionStatus = renewal?.Status,
        };
    }

    private static PolicyDto MapToDto(Policy p)
    {
        var quote = p.BoundQuote;
        // Written premium to date (bound premium plus issued endorsements), so commission follows endorsements.
        var premium = p.PremiumAmount;
        var effectiveCarrier = quote?.EffectiveCarrierRate ?? 0;
        var effectiveSMM = quote?.EffectiveSMMRate ?? 0;
        var effectiveAgent = quote?.EffectiveAgentRate ?? 0;

        return new PolicyDto
        {
            Id = p.Id,
            PolicyNumber = p.PolicyNumber,
            SubmissionId = p.SubmissionId,
            SubmissionNumber = p.Submission?.SubmissionNumber ?? "",
            InsuredId = p.Submission?.InsuredId ?? Guid.Empty,
            InsuredName = p.Submission?.Insured?.DisplayName ?? "",
            InsuredState = p.Submission?.Insured?.State ?? "",
            CarrierId = p.CarrierId,
            CarrierName = p.Carrier?.Name ?? "",
            LineOfBusiness = p.LineOfBusiness,
            EffectiveDate = p.EffectiveDate,
            ExpirationDate = p.ExpirationDate,
            PremiumAmount = p.PremiumAmount,
            TaxesAndFees = p.TaxesAndFees,
            TotalPremium = p.TotalPremium,
            Status = p.Status,
            BoundDate = p.BoundDate,
            IssuedDate = p.IssuedDate,
            CancelledDate = p.CancelledDate,
            NonRenewedDate = p.NonRenewedDate,
            BoundQuoteId = p.BoundQuoteId,
            CarrierCommissionRate = effectiveCarrier,
            SMMRetentionRate = effectiveSMM,
            AgentCommissionRate = effectiveAgent,
            CarrierCommissionAmount = Math.Round(premium * effectiveCarrier, 2),
            SMMRetentionAmount = Math.Round(premium * effectiveSMM, 2),
            AgentCommissionAmount = Math.Round(premium * effectiveAgent, 2),
            CoverageDescription = quote?.CoverageDescription,
            Deductible = quote?.Deductible,
            Limit = quote?.Limit,
            UninsuredMotoristLimit = quote?.UninsuredMotoristLimit,
            MedicalPaymentsLimit = quote?.MedicalPaymentsLimit,
            Transactions = MapTransactionDtos(p),
            CreatedAt = p.CreatedAt,
        };
    }

    private static string NormalizeState(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var trimmed = value.Trim();
        if (trimmed.Length != 2) return trimmed;

        return trimmed.ToUpperInvariant() switch
        {
            "AL" => "Alabama",
            "AR" => "Arkansas",
            "FL" => "Florida",
            "GA" => "Georgia",
            "LA" => "Louisiana",
            "MD" => "Maryland",
            "MS" => "Mississippi",
            "NC" => "North Carolina",
            "OK" => "Oklahoma",
            "PA" => "Pennsylvania",
            "SC" => "South Carolina",
            "TN" => "Tennessee",
            "TX" => "Texas",
            "VA" => "Virginia",
            _ => trimmed
        };
    }

    private static bool ContainsAny(string value, params string[] needles)
    {
        return needles.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    private static List<PolicyTransactionDto> MapTransactionDtos(Policy policy)
    {
        var versions = policy.Versions.ToDictionary(v => v.Id);
        return policy.Transactions
            .OrderBy(t => t.ProcessedAt)
            .Select(t => MapToTransactionDto(t, versions))
            .ToList();
    }

    private static PolicyTransactionDto MapToTransactionDto(PolicyTransaction t)
        => MapToTransactionDto(t, new Dictionary<Guid, PolicyVersion>());

    private static PolicyTransactionDto MapToTransactionDto(PolicyTransaction t, IReadOnlyDictionary<Guid, PolicyVersion> versions) => new()
    {
        Id = t.Id,
        PolicyId = t.PolicyId,
        TransactionType = t.TransactionType,
        Status = t.Status,
        TransactionNumber = t.TransactionNumber,
        EffectiveDate = t.EffectiveDate,
        ExpirationDate = t.ExpirationDate,
        SourceQuoteId = t.SourceQuoteId,
        RenewalQuoteId = t.RenewalQuoteId,
        EndorsementQuoteId = t.EndorsementQuoteId,
        PriorPolicyVersionId = t.PriorPolicyVersionId,
        ResultingPolicyVersionId = t.ResultingPolicyVersionId,
        PriorVersion = t.PriorPolicyVersionId.HasValue && versions.TryGetValue(t.PriorPolicyVersionId.Value, out var priorVersion)
            ? MapToVersionSummaryDto(priorVersion)
            : null,
        ResultingVersion = t.ResultingPolicyVersionId.HasValue && versions.TryGetValue(t.ResultingPolicyVersionId.Value, out var resultingVersion)
            ? MapToVersionSummaryDto(resultingVersion)
            : null,
        RequestedById = t.RequestedById,
        RequestedAt = t.RequestedAt,
        ReviewedById = t.ReviewedById,
        ReviewedAt = t.ReviewedAt,
        ApprovedById = t.ApprovedById,
        ApprovedAt = t.ApprovedAt,
        IssuedById = t.IssuedById,
        IssuedAt = t.IssuedAt,
        CompletedById = t.CompletedById,
        CompletedAt = t.CompletedAt,
        ReasonCode = t.ReasonCode,
        ReasonText = t.ReasonText,
        EndorsementDescription = t.EndorsementDescription,
        PriorPolicyId = t.PriorPolicyId,
        CancellationReason = t.CancellationReason,
        CancellationMethod = t.CancellationMethod,
        CancellationDetail = t.CancellationDetail == null ? null : new PolicyCancellationDetailDto
        {
            ReasonCode = t.CancellationDetail.ReasonCode,
            ReasonLabel = t.CancellationDetail.ReasonLabel,
            ReasonCategory = t.CancellationDetail.ReasonCategory,
            ReasonLanguageTemplate = t.CancellationDetail.ReasonLanguageTemplate,
            ReasonInputsJson = t.CancellationDetail.ReasonInputsJson,
            ResolvedReasonLanguage = t.CancellationDetail.ResolvedReasonLanguage,
            NoticeMailingDate = t.CancellationDetail.NoticeMailingDate,
            NoticeRequirementDays = t.CancellationDetail.NoticeRequirementDays,
            MailingDays = t.CancellationDetail.MailingDays,
            CancellationEffectiveDate = t.CancellationDetail.CancellationEffectiveDate,
            Method = t.CancellationDetail.Method,
            NoticeTemplateId = t.CancellationDetail.NoticeTemplateId,
            NoticeTemplateName = t.CancellationDetail.NoticeTemplate?.Name,
            StatutoryMinimumNoticeDays = t.CancellationDetail.StatutoryMinimumNoticeDays,
            StatutoryMinimumMailingDays = t.CancellationDetail.StatutoryMinimumMailingDays,
            StatutoryCitation = t.CancellationDetail.StatutoryCitation,
            MailedDate = t.CancellationDetail.MailedDate,
            ProofOfMailingMethod = t.CancellationDetail.ProofOfMailingMethod,
            ProofOfMailingReference = t.CancellationDetail.ProofOfMailingReference,
            ProofOfMailingAttachmentId = t.CancellationDetail.ProofOfMailingAttachmentId,
            ProofOfMailingRecordedAt = t.CancellationDetail.ProofOfMailingRecordedAt,
            AdditionalInterestCopyCount = t.CancellationDetail.AdditionalInterestCopyCount,
        },
        NonRenewalDetail = t.NonRenewalDetail == null ? null : new PolicyNonRenewalDetailDto
        {
            Reason = t.NonRenewalDetail.Reason,
            NoticeMailingDate = t.NonRenewalDetail.NoticeMailingDate,
            NoticeRequirementDays = t.NonRenewalDetail.NoticeRequirementDays,
            MailingDays = t.NonRenewalDetail.MailingDays,
            NonRenewalEffectiveDate = t.NonRenewalDetail.NonRenewalEffectiveDate,
            Method = t.NonRenewalDetail.Method,
            NoticeTemplateId = t.NonRenewalDetail.NoticeTemplateId,
            NoticeTemplateName = t.NonRenewalDetail.NoticeTemplate?.Name,
        },
        ReinstatementDetail = t.ReinstatementDetail == null ? null : new PolicyReinstatementDetailDto
        {
            ReinstatementEffectiveDate = t.ReinstatementDetail.ReinstatementEffectiveDate,
            Reason = t.ReinstatementDetail.Reason,
            Notes = t.ReinstatementDetail.Notes,
        },
        RewriteDetail = t.RewriteDetail == null ? null : new PolicyRewriteDetailDto
        {
            SourcePolicyId = t.RewriteDetail.SourcePolicyId,
            SourcePolicyVersionId = t.RewriteDetail.SourcePolicyVersionId,
            ReplacementQuoteId = t.RewriteDetail.ReplacementQuoteId,
            ReplacementQuoteNumber = t.RewriteDetail.ReplacementQuote?.QuoteNumber,
            ReplacementPolicyId = t.RewriteDetail.ReplacementPolicyId,
            ReplacementPolicyNumber = t.RewriteDetail.ReplacementPolicy?.PolicyNumber,
            Reason = t.RewriteDetail.Reason,
            Notes = t.RewriteDetail.Notes,
        },
        CancellationComplianceChecklist = DeserializeChecklist(t.CancellationComplianceChecklistJson),
        CancellationLegalRequirementSnapshotJson = t.CancellationLegalRequirementSnapshotJson,
        PremiumCalculationMethod = t.PremiumCalculationMethod,
        PremiumCalculationJson = t.PremiumCalculationJson,
        PremiumBefore = t.PremiumBefore,
        PremiumChange = t.PremiumChange,
        NewTotalPremium = t.NewTotalPremium,
        PremiumAfter = t.PremiumAfter,
        TaxesAndFeesDelta = t.TaxesAndFeesDelta,
        CommissionDelta = t.CommissionDelta,
        BillingModeSnapshot = t.BillingModeSnapshot,
        ExternalReference = t.ExternalReference,
        VoidsPolicyTransactionId = t.VoidsPolicyTransactionId,
        ReversesPolicyTransactionId = t.ReversesPolicyTransactionId,
        ProcessedByName = t.ProcessedBy != null
            ? $"{t.ProcessedBy.FirstName} {t.ProcessedBy.LastName}".Trim()
            : "",
        ProcessedAt = t.ProcessedAt,
        Notes = t.Notes,
    };

    private static PolicyVersionSummaryDto MapToVersionSummaryDto(PolicyVersion version) => new()
    {
        Id = version.Id,
        VersionNumber = version.VersionNumber,
        EffectiveDate = version.EffectiveDate,
        ExpirationDate = version.ExpirationDate,
        Status = version.Status,
        PremiumAmount = version.PremiumAmount,
        TaxesAndFees = version.TaxesAndFees,
        TotalPremium = version.TotalPremium,
        RatingSnapshotId = version.RatingSnapshotId,
        CreatedAt = version.CreatedAt,
    };

    private static IReadOnlyList<CancellationComplianceChecklistItemDto> DeserializeChecklist(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        try
        {
            return JsonSerializer.Deserialize<IReadOnlyList<CancellationComplianceChecklistItemDto>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static PolicyTransactionComplianceChecklist BuildComplianceChecklist(
        PolicyTransaction transaction,
        IReadOnlyList<CancellationComplianceChecklistItemDto> items,
        IReadOnlyList<LegalRequirementSection> legalRequirements,
        Guid completedById)
    {
        var requirementsById = legalRequirements.ToDictionary(r => r.Id);
        var completedAt = DateTime.UtcNow;
        var checklist = new PolicyTransactionComplianceChecklist
        {
            PolicyTransaction = transaction,
            PolicyTransactionId = transaction.Id,
            Purpose = transaction.TransactionType.ToString(),
        };

        foreach (var item in items)
        {
            var requirementIds = item.RequirementSectionIds.Length == 0
                ? new Guid?[] { null }
                : item.RequirementSectionIds.Select(id => (Guid?)id);

            foreach (var requirementId in requirementIds)
            {
                requirementsById.TryGetValue(requirementId ?? Guid.Empty, out var requirement);
                checklist.Items.Add(new PolicyTransactionComplianceChecklistItem
                {
                    Key = item.Key,
                    Label = item.Label,
                    IsCompleted = item.IsCompleted,
                    LegalRequirementSectionId = requirementId,
                    CompletedById = item.IsCompleted ? completedById : null,
                    CompletedAt = item.IsCompleted ? completedAt : null,
                    SnapshotJson = requirement == null
                        ? JsonSerializer.Serialize(item)
                        : JsonSerializer.Serialize(new
                        {
                            requirement.Id,
                            requirement.State,
                            requirement.Category,
                            requirement.Topic,
                            requirement.RequirementText,
                            requirement.Citations,
                            requirement.LastVerifiedAt
                        }),
                });
            }
        }

        return checklist;
    }

    private static string BuildControlBlockMessage(string action, IReadOnlyList<UnderwritingControlEnforcementResultDto> blockers)
    {
        var labels = blockers.Take(3).Select(b => b.Label);
        var suffix = blockers.Count > 3 ? $" and {blockers.Count - 3} more" : "";
        return $"Resolve published underwriting control blockers before {action}: {string.Join(", ", labels)}{suffix}.";
    }

    private static string BuildRequiredDocumentsMessage(IReadOnlyList<QuoteChecklistItemDto> items)
    {
        var labels = items.Take(3).Select(i => i.Label);
        var suffix = items.Count > 3 ? $" and {items.Count - 3} more" : "";
        return $"Complete required issue documents before issuing this policy: {string.Join(", ", labels)}{suffix}.";
    }

    private async Task<Result<NoticeRequirementRule>> ResolveNoticeRuleAsync(Policy policy, NoticeRuleType noticeType, string? reasonCode, DateOnly mailingDate)
    {
        var state = NoticeRequirementRuleResolver.ToStateCode(policy.Submission?.Insured?.State);
        var candidates = await Db.Set<NoticeRequirementRule>()
            .Where(r => r.IsActive && r.StateCode == state && r.NoticeType == noticeType)
            .ToListAsync();
        var rule = NoticeRequirementRuleResolver.Resolve(
            candidates, state, noticeType, policy.LineOfBusiness,
            NoticeRequirementRuleResolver.IsNonPaymentReason(reasonCode), mailingDate);
        return rule is null
            ? Result<NoticeRequirementRule>.Failure("NOTICE_RULE_MISSING", NoticeRequirementRuleService.MissingRuleMessage(state, noticeType))
            : Result<NoticeRequirementRule>.Success(rule);
    }

    /// <summary>Additional interests that get their own copy of a cancellation notice: loss payees and additional insureds on the policy's line.</summary>
    private async Task<Result<int>> GenerateAdditionalInterestNoticeCopiesAsync(
        IDocumentGenerationService documents,
        Guid templateId,
        Policy policy,
        PolicyTransaction transaction,
        Guid userId)
    {
        var interests = await Db.Set<SubmissionAdditionalInterest>()
            .AsNoTracking()
            .Where(i => i.SubmissionId == policy.SubmissionId
                && !i.IsDeleted
                && i.LineOfBusiness == policy.LineOfBusiness
                && (i.LossPayee || i.AdditionalInsured))
            .OrderBy(i => i.Name)
            .ToListAsync();

        var count = 0;
        foreach (var interest in interests)
        {
            var role = interest.LossPayee ? "Loss Payee" : "Additional Insured";
            var recipient = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["Recipient.Name"] = interest.Name,
                ["Recipient.AddressLine1"] = interest.AddressLine1,
                ["Recipient.AddressLine2"] = interest.AddressLine2,
                ["Recipient.City"] = interest.City,
                ["Recipient.State"] = interest.State,
                ["Recipient.ZipCode"] = interest.ZipCode,
                ["Recipient.FullAddress"] = string.Join(", ", new[] { interest.AddressLine1, interest.AddressLine2, interest.City, interest.State, interest.ZipCode }
                    .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim())),
                ["Recipient.Role"] = role,
                ["Recipient.IsCopy"] = "Yes",
            };
            var copy = await documents.GenerateNoticeCopyAsync(
                templateId, policy.Id, transaction.Id, DocumentType.CancellationNonRenewal, userId, recipient, $"copy - {interest.Name}");
            if (!copy.IsSuccess)
                return Result<int>.Failure(copy.ErrorCode ?? "NOTICE_GENERATION_FAILED", $"Copy for {interest.Name}: {copy.ErrorMessage}");
            count++;
        }
        return Result<int>.Success(count);
    }

    public async Task<Result<PolicyTransactionDto>> RecordCancellationProofOfMailingAsync(
        Guid policyId,
        Guid transactionId,
        RecordProofOfMailingDto dto,
        UserAccessScope access)
    {
        var policy = await Db.Set<Policy>()
            .Where(p => p.Id == policyId && !p.IsDeleted)
            .ForAccessScope(access)
            .FirstOrDefaultAsync();
        if (policy == null) return Result<PolicyTransactionDto>.Failure("NOT_FOUND", "Policy not found.");

        var transaction = await Db.Set<PolicyTransaction>()
            .Include(t => t.CancellationDetail)
            .Include(t => t.ProcessedBy)
            .FirstOrDefaultAsync(t => t.Id == transactionId && t.PolicyId == policyId && !t.IsDeleted);
        if (transaction == null)
            return Result<PolicyTransactionDto>.Failure("TRANSACTION_NOT_FOUND", "Cancellation transaction not found.");
        if (transaction.TransactionType != TransactionType.Cancellation || transaction.CancellationDetail == null)
            return Result<PolicyTransactionDto>.Failure("INVALID_TRANSACTION_TYPE", "Proof of mailing can only be recorded on a cancellation notice.");
        if (string.IsNullOrWhiteSpace(dto.Method))
            return Result<PolicyTransactionDto>.Failure("PROOF_METHOD_REQUIRED", "Say how the notice was mailed (for example Certified Mail or Certificate of Mailing).");

        var detail = transaction.CancellationDetail;
        if (dto.MailedDate < detail.NoticeMailingDate)
            return Result<PolicyTransactionDto>.Failure("INVALID_MAILED_DATE", "The mailed date can't be before the notice mailing date.");
        if (dto.MailedDate > detail.NoticeMailingDate)
            return Result<PolicyTransactionDto>.Failure("NOTICE_MAILED_LATE",
                $"The notice was mailed after its notice mailing date ({detail.NoticeMailingDate:MM/dd/yyyy}), so the cancellation date no longer gives the required notice. Rescind this notice and issue a new one.");
        if (dto.AttachmentId.HasValue)
        {
            var attachmentExists = await Db.Set<Attachment>().AnyAsync(a => a.Id == dto.AttachmentId.Value && !a.IsDeleted);
            if (!attachmentExists)
                return Result<PolicyTransactionDto>.Failure("ATTACHMENT_NOT_FOUND", "The proof-of-mailing attachment was not found.");
        }

        detail.MailedDate = dto.MailedDate;
        detail.ProofOfMailingMethod = dto.Method.Trim();
        detail.ProofOfMailingReference = string.IsNullOrWhiteSpace(dto.Reference) ? null : dto.Reference.Trim();
        detail.ProofOfMailingAttachmentId = dto.AttachmentId;
        detail.ProofOfMailingRecordedAt = DateTime.UtcNow;
        detail.ProofOfMailingRecordedById = access.UserId;
        detail.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();

        return Result<PolicyTransactionDto>.Success(MapToTransactionDto(transaction));
    }

    private async Task<Result> EnsurePostBindRequirementsCompleteAsync(Guid quoteId, string action)
    {
        var checklist = (IQuoteChecklistService?)_sp.GetService(typeof(IQuoteChecklistService));
        if (checklist == null)
            return Result.Success();

        var postBindItems = await checklist.GetForQuoteAsync(quoteId, UserAccessScope.All(Guid.Empty), [UnderwritingControlStage.PostBind]);
        if (!postBindItems.IsSuccess)
            return Result.Failure(postBindItems.ErrorCode ?? "POST_BIND_REQUIREMENTS_ERROR", postBindItems.ErrorMessage ?? "Unable to load post-bind requirements.");

        var incompleteRequiredItems = postBindItems.Value!
            .Where(i => i.IsBlocker && !i.IsCompleted)
            .ToList();

        if (incompleteRequiredItems.Count == 0)
            return Result.Success();

        var labels = incompleteRequiredItems.Take(3).Select(i => i.Label);
        var suffix = incompleteRequiredItems.Count > 3 ? $" and {incompleteRequiredItems.Count - 3} more" : "";
        return Result.Failure("POST_BIND_REQUIREMENTS_INCOMPLETE", $"Complete required post-bind items before {action}: {string.Join(", ", labels)}{suffix}.");
    }

    private async Task<Result> EnsureLargeEndorsementAuthorityAsync(
        PolicyTransaction transaction,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var premiumChange = Math.Abs(transaction.PremiumChange);
        if (premiumChange <= LargeEndorsementPremiumChangeThreshold)
            return Result.Success();

        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var formattedChange = premiumChange.ToString("C", CultureInfo.GetCultureInfo("en-US"));
        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.PolicyTransaction,
                transaction.Id,
                "policy.endorsement.large-premium-change",
                "Large endorsement premium change",
                AppPermissions.UnderwritingAuthorityApprove,
                "LargeEndorsementPremiumChange",
                $"Endorsement premium change of {formattedChange} exceeds the {LargeEndorsementPremiumChangeThreshold.ToString("C", CultureInfo.GetCultureInfo("en-US"))} authority threshold.",
                JsonSerializer.Serialize(new
                {
                    transaction.PolicyId,
                    transaction.TransactionNumber,
                    transaction.PremiumBefore,
                    transaction.PremiumChange,
                    transaction.NewTotalPremium,
                    Threshold = LargeEndorsementPremiumChangeThreshold
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task<Result> EnsureReturnPremiumOverrideAuthorityAsync(
        Policy policy,
        PolicyTransaction transaction,
        ReturnPremiumCalculation calculation,
        decimal bookedReturnPremium,
        string reason,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Policy,
                policy.Id,
                "policy.cancellation.return-premium-override",
                "Return premium override",
                AppPermissions.UnderwritingAuthorityApprove,
                "ReturnPremiumOverride",
                "Overriding the calculated return premium requires underwriting authority approval.",
                JsonSerializer.Serialize(new
                {
                    PolicyId = policy.Id,
                    policy.PolicyNumber,
                    TransactionId = transaction.Id,
                    transaction.TransactionNumber,
                    calculation.Method,
                    CalculatedReturnPremium = calculation.ReturnPremium,
                    OverrideReturnPremium = bookedReturnPremium,
                    Reason = reason,
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task<Result> EnsureReinstatementAuthorityAsync(
        Policy policy,
        ReinstatePolicyDto dto,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Policy,
                policy.Id,
                "policy.reinstatement",
                "Policy reinstatement",
                AppPermissions.UnderwritingAuthorityApprove,
                "PolicyReinstatement",
                "Policy reinstatement requires underwriting authority approval.",
                JsonSerializer.Serialize(new
                {
                    PolicyId = policy.Id,
                    policy.PolicyNumber,
                    policy.Status,
                    policy.CancelledDate,
                    dto.ReinstatedDate,
                    Reason = dto.Reason.Trim()
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task<Result> EnsureRewriteCompletionAuthorityAsync(
        Policy sourcePolicy,
        PolicyTransaction transaction,
        Policy replacementPolicy,
        CompleteRewritePolicyDto dto,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.PolicyTransaction,
                transaction.Id,
                "policy.rewrite.complete",
                "Complete policy rewrite",
                AppPermissions.UnderwritingAuthorityApprove,
                "PolicyRewriteCompletion",
                "Completing a policy rewrite requires underwriting authority approval.",
                JsonSerializer.Serialize(new
                {
                    SourcePolicyId = sourcePolicy.Id,
                    SourcePolicyNumber = sourcePolicy.PolicyNumber,
                    RewriteTransactionId = transaction.Id,
                    transaction.TransactionNumber,
                    transaction.EffectiveDate,
                    dto.CompletedDate,
                    ReplacementPolicyId = replacementPolicy.Id,
                    ReplacementPolicyNumber = replacementPolicy.PolicyNumber,
                    ReplacementQuoteId = replacementPolicy.BoundQuoteId
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task<Result> EnsureNonRenewalNoticeAuthorityAsync(
        Policy policy,
        NonRenewPolicyDto dto,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Policy,
                policy.Id,
                "policy.nonrenewal.issue-notice",
                "Issue non-renewal notice",
                AppPermissions.UnderwritingAuthorityApprove,
                "PolicyNonRenewalNotice",
                "Issuing a non-renewal notice requires underwriting authority approval.",
                JsonSerializer.Serialize(new
                {
                    PolicyId = policy.Id,
                    policy.PolicyNumber,
                    policy.Status,
                    policy.EffectiveDate,
                    policy.ExpirationDate,
                    dto.NonRenewedDate,
                    dto.NoticeMailingDate,
                    dto.NoticeRequirementDays,
                    dto.MailingDays,
                    Reason = dto.Reason?.Trim()
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task<Result> EnsureNonRenewalMarkAuthorityAsync(
        Policy policy,
        MarkNonRenewalDto dto,
        Guid currentUserId,
        IReadOnlyCollection<string> currentUserPermissions)
    {
        var authorityApproval = (IAuthorityApprovalService?)_sp.GetService(typeof(IAuthorityApprovalService));
        if (authorityApproval == null)
            return Result.Success();

        var authority = await authorityApproval.EvaluateAsync(
            new AuthorityApprovalEvaluationRequest(
                AuthorityApprovalTargetType.Policy,
                policy.Id,
                "policy.nonrenewal.mark",
                "Mark policy for non-renewal",
                AppPermissions.UnderwritingAuthorityApprove,
                "PolicyNonRenewalMark",
                "Marking a policy for non-renewal requires underwriting authority approval.",
                JsonSerializer.Serialize(new
                {
                    PolicyId = policy.Id,
                    policy.PolicyNumber,
                    policy.Status,
                    policy.EffectiveDate,
                    policy.ExpirationDate,
                    dto.NonRenewedDate,
                    Reason = dto.Reason.Trim()
                }),
                null),
            currentUserPermissions,
            currentUserId);

        return authority.Allowed
            ? Result.Success()
            : Result.Failure("AUTHORITY_APPROVAL_REQUIRED", authority.Message);
    }

    private async Task CreateNonRenewalNoticeTaskAsync(Policy policy, PolicyTransaction transaction)
    {
        var db = Db;
        var taskType = await db.Set<TaskType>()
            .FirstOrDefaultAsync(t => t.Name == NonRenewalNoticeTaskTypeName && !t.IsDeleted);
        if (taskType == null)
        {
            taskType = new TaskType
            {
                Name = NonRenewalNoticeTaskTypeName,
                Description = "Prepare and issue the required non-renewal notice.",
                DefaultPriority = TaskPriority.Medium,
                AssignedRoleTemplate = "AssistantUW",
                DueDateFormula = "P1D",
                IsActive = true,
            };
            db.Set<TaskType>().Add(taskType);
        }
        else if (!taskType.IsActive)
        {
            taskType.IsActive = true;
            taskType.UpdatedAt = DateTime.UtcNow;
        }

        db.Set<TaskInstance>().Add(new TaskInstance
        {
            TaskType = taskType,
            EntityType = TaskEntityType.PolicyTransaction,
            EntityId = transaction.Id,
            AssignedUserId = policy.Submission.AssistantUWId,
            AssignedRoleExpression = policy.Submission.AssistantUWId.HasValue ? null : "AssistantUW",
            Status = TaskInstanceStatus.Open,
            Priority = taskType.DefaultPriority,
            DueDate = DateTime.UtcNow.AddDays(1),
            ReferenceUrl = $"/policies/{policy.Id}",
        });
    }
}
