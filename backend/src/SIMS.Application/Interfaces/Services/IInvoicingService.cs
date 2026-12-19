using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;

namespace SIMS.Application.Interfaces.Services;

public interface IInvoicingService
{
    Task<Result<InvoiceDetailDto>> BindAsync(CreateInvoiceRequest req, Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<InvoiceSummaryDto>> GetInvoicesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<InvoiceSummaryDto>> GetInvoicesAsync(Guid? policyId, CancellationToken ct = default);
    Task<Result<InvoiceDetailDto>> GetInvoiceAsync(long id, CancellationToken ct = default);

    /// <summary>
    /// Offsets the open credit notes booked for <paramref name="creditTransactionId"/> against
    /// <paramref name="invoiceId"/> (and their matching payables), up to the smaller open balance.
    /// Returns the amount offset; 0 when there is nothing open to apply.
    /// </summary>
    Task<Result<decimal>> ApplyCreditNotesAsync(Guid creditTransactionId, long invoiceId, string reason, Guid userId, CancellationToken ct = default);
}
