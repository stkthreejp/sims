using SIMS.Domain.Enums;

namespace SIMS.Application.DTOs.Bordereaux;

public record BordereauxRunDto(
    Guid Id,
    Guid BordereauxProfileId,
    string ProfileName,
    int RunNumber,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    BordereauxRunStatus Status,
    BordereauxReconciliationStatus ReconciliationStatus,
    Guid? GeneratedById,
    DateTime? GeneratedAt,
    string? LondonBordereauxBlobPath,
    string? LondonBordereauxFileName,
    string? LondonBordereauxContentType,
    string? AccountCurrentBlobPath,
    string? AccountCurrentFileName,
    string? AccountCurrentContentType,
    int BordereauxRowCount,
    int AccountCurrentRowCount,
    string DetailRowCountsJson,
    string ValidationSummaryJson,
    string ReconciliationSummaryJson,
    string ProfileSnapshotJson,
    string SourceRowsSnapshotJson,
    DateTime? SubmittedAt = null,
    Guid? SubmittedById = null,
    string? SubmissionReference = null,
    DateTime? UnsubmittedAt = null,
    Guid? UnsubmittedById = null,
    string? UnsubmitReason = null);

public record CreatePremiumBordereauxRunRequest(
    DateOnly PeriodStart,
    DateOnly PeriodEnd);

public record ReconcileBordereauxRunRequest(
    int AccountCurrentRowCount,
    decimal AccountCurrentGrossPremiumTotal,
    decimal AccountCurrentGrossCommissionTotal,
    decimal AccountCurrentFeesTotal,
    decimal AccountCurrentNetDueCarrierTotal);

/// <summary>Optional note recorded when a run is marked sent to the carrier (e.g. the email subject or date sent).</summary>
public record MarkBordereauxRunSubmittedRequest(
    string? SubmissionReference);

/// <summary>Why a submission is being undone (required, kept on the run for audit).</summary>
public record UndoBordereauxRunSubmissionRequest(
    string? Reason);

public enum BordereauxRunFileKind
{
    LondonBordereaux = 1,
    AccountCurrent = 2,
}
