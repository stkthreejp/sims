namespace SIMS.Domain.Entities.Bordereaux;

/// <summary>
/// Once-and-only-once ledger for carrier reporting. One row per invoice that has gone
/// to a carrier on a submitted bordereaux run. Unique per (carrier, invoice), so the
/// same transaction can never be reported to the same carrier twice, even through a
/// second profile with an overlapping scope.
/// </summary>
public class BordereauxReportedItem : BaseEntity
{
    public Guid BordereauxRunId { get; set; }
    public Guid BordereauxProfileId { get; set; }
    public Guid CarrierId { get; set; }
    public long InvoiceId { get; set; }
    public Guid PolicyTransactionId { get; set; }
    public DateOnly ReportingDate { get; set; }
    public DateTime ReportedAt { get; set; } = DateTime.UtcNow;

    public BordereauxRun Run { get; set; } = null!;
}
