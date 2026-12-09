using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>
/// Fires the billing workflow events (see <see cref="WorkflowEventCatalog"/>) against the invoice's
/// policy transaction. Invoices with no policy transaction fire nothing. The engine is resolved
/// lazily so services/tests constructed without it keep working.
/// </summary>
internal static class WorkflowBillingEvents
{
    public static Task InvoiceCreatedAsync(IServiceProvider sp, Invoice invoice) =>
        FireAsync(sp, "invoice.created", invoice, receipt: null, amountApplied: null);

    public static async Task CashAppliedAsync(IServiceProvider sp, Invoice invoice, Receipt receipt, decimal amountApplied, bool becamePaid)
    {
        await FireAsync(sp, "payment.cash.applied", invoice, receipt, amountApplied);
        if (becamePaid)
            await FireAsync(sp, "invoice.paid", invoice, receipt, amountApplied);
    }

    private static async Task FireAsync(IServiceProvider sp, string eventName, Invoice invoice, Receipt? receipt, decimal? amountApplied)
    {
        if (!invoice.PolicyTransactionId.HasValue)
            return;
        if (sp.GetService(typeof(IWorkflowEngineService)) is not IWorkflowEngineService engine)
            return;

        var context = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["InvoiceId"] = invoice.Id,
            ["InvoiceNumber"] = invoice.InvoiceNumber,
            ["InvoiceDate"] = invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ["InvoiceTotal"] = invoice.TotalAmount,
            ["InvoiceStatus"] = invoice.Status,
        };
        if (receipt != null)
        {
            context["ReceiptNumber"] = receipt.ReceiptNumber;
            context["ReceivedDate"] = receipt.ReceivedDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }
        if (amountApplied.HasValue)
            context["AmountApplied"] = amountApplied.Value;

        await engine.FireEventAsync(eventName, TaskEntityType.PolicyTransaction, invoice.PolicyTransactionId.Value, context);
    }
}
