namespace SIMS.Domain.Entities.Accounting;

/// <summary>
/// A credit note (negative invoice, CR-) offset against a positive invoice without cash moving,
/// e.g. a cancellation's return premium applied to the reinstatement invoice (WS11).
/// The receivable and payable entries of the two invoices already cancel in the ledger, so the
/// offset only closes both in the sub-ledger.
/// </summary>
public class CreditNoteApplication
{
    public long Id { get; set; }
    public int TenantId { get; set; } = 1;
    public long CreditInvoiceId { get; set; }
    public long InvoiceId { get; set; }
    public decimal Amount { get; set; }            // positive amount offset on each side
    public string? Reason { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Invoice CreditInvoice { get; set; } = null!;
    public Invoice Invoice { get; set; } = null!;
}
