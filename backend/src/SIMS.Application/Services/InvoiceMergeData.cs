using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;

namespace SIMS.Application.Services;

/// <summary>
/// Merge fields for a printable invoice: the newest non-voided invoice on a policy transaction,
/// its lines (premium first, then each fee/tax) and the agent it is billed to. Used by Doc Library
/// PDF generation and by automated emails.
/// </summary>
public static class InvoiceMergeData
{
    public const string LinesBlock = "InvoiceLines";

    public static async Task AddAsync(DbContext db, DocumentMergeData data, Guid policyTransactionId)
    {
        var invoice = await db.Set<Invoice>()
            .AsNoTracking()
            .Include(i => i.Lines)
            .Where(i => i.PolicyTransactionId == policyTransactionId && i.Status != "Voided")
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.Id)
            .FirstOrDefaultAsync();

        if (invoice == null)
            return;

        var d = data.Values;
        var balance = invoice.TotalAmount - invoice.ClearedAmount;
        d["Invoice.Number"] = invoice.InvoiceNumber;
        d["Invoice.Date"] = invoice.InvoiceDate;
        d["Invoice.EffectiveDate"] = invoice.EffectiveDate;
        d["Invoice.Status"] = invoice.Status;
        d["Invoice.GrossPremium"] = invoice.GrossPremium;
        d["Invoice.TotalFees"] = invoice.TotalFees;
        d["Invoice.TotalAmount"] = invoice.TotalAmount;
        d["Invoice.AgentCommission"] = invoice.AgentCommissionAmount;
        d["Invoice.NetAmountDue"] = invoice.TotalAmount - invoice.AgentCommissionAmount;
        d["Invoice.AmountPaid"] = invoice.ClearedAmount;
        d["Invoice.BalanceDue"] = balance;
        d["InvoiceNumber"] = invoice.InvoiceNumber;
        d["InvoiceTotal"] = invoice.TotalAmount;

        var rows = new List<IReadOnlyDictionary<string, object?>>
        {
            Row("Premium", "Premium", invoice.GrossPremium),
        };
        rows.AddRange(invoice.Lines
            .OrderBy(l => l.Id)
            .Select(l => Row(l.FeeDisplayName, l.FeeCategory, l.Amount)));
        data.RepeatingValues[LinesBlock] = rows;

        var agent = await (
                from t in db.Set<PolicyTransaction>()
                join p in db.Set<Policy>() on t.PolicyId equals p.Id
                join s in db.Set<Submission>() on p.SubmissionId equals s.Id
                where t.Id == policyTransactionId && s.AgentId != null
                select s.AgentId)
            .FirstOrDefaultAsync();
        if (agent == null)
            return;

        var billTo = await db.Set<Agent>()
            .AsNoTracking()
            .Include(a => a.Locations)
            .FirstOrDefaultAsync(a => a.Id == agent.Value);
        if (billTo == null)
            return;

        var location = billTo.Locations.Where(l => !l.IsDeleted).OrderByDescending(l => l.IsPrimary).FirstOrDefault();
        d["Invoice.BillToName"] = string.IsNullOrWhiteSpace(billTo.AgencyName) ? billTo.Name : billTo.AgencyName;
        d["Invoice.BillToAttention"] = billTo.Name;
        d["Invoice.BillToAddressLine1"] = location?.AddressLine1;
        d["Invoice.BillToAddressLine2"] = location?.AddressLine2;
        d["Invoice.BillToCityStateZip"] = location == null
            ? null
            : $"{location.City}{(string.IsNullOrWhiteSpace(location.City) ? "" : ", ")}{location.State} {location.ZipCode}".Trim();
        d["Invoice.BillToEmail"] = billTo.Email;
    }

    private static IReadOnlyDictionary<string, object?> Row(string description, string category, decimal amount) =>
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["LineDescription"] = description,
            ["LineCategory"] = category,
            ["LineAmount"] = amount,
        };

    /// <summary>Starter printable invoice for the Doc Library (seeded once; admins can restyle it).</summary>
    public const string StandardInvoiceTemplateName = "Standard Invoice";

    public const string StandardInvoiceHtml = """
        <table style="border:none;width:100%"><tr>
          <td style="border:none;vertical-align:top"><h1>{{CompanyName}}</h1></td>
          <td style="border:none;text-align:right;vertical-align:top">
            <h2>INVOICE</h2>
            <p><strong>Invoice #:</strong> {{Invoice.Number}}<br/>
            <strong>Invoice date:</strong> {{Invoice.Date}}<br/>
            <strong>Policy #:</strong> {{PolicyNumber}}<br/>
            <strong>Transaction:</strong> {{TransactionType}} {{TransactionNumber}}</p>
          </td>
        </tr></table>
        <table style="border:none;width:100%"><tr>
          <td style="border:none;vertical-align:top;width:50%">
            <p><strong>Bill to</strong><br/>
            {{Invoice.BillToName}}<br/>
            Attn: {{Invoice.BillToAttention}}<br/>
            {{Invoice.BillToAddressLine1}}<br/>
            {{Invoice.BillToCityStateZip}}</p>
          </td>
          <td style="border:none;vertical-align:top;width:50%">
            <p><strong>Named insured</strong><br/>
            {{Insured.DisplayName}}<br/>
            {{Insured.FullAddress}}</p>
            <p><strong>Policy period:</strong> {{EffectiveDate}} to {{ExpirationDate}}<br/>
            <strong>Transaction effective:</strong> {{TransactionEffectiveDate}}</p>
          </td>
        </tr></table>
        <table>
          <tr><th>Description</th><th>Type</th><th style="text-align:right">Amount</th></tr>
          {{#InvoiceLines}}<tr><td>{{LineDescription}}</td><td>{{LineCategory}}</td><td style="text-align:right">{{LineAmount | currency}}</td></tr>{{/InvoiceLines}}
          <tr><td colspan="2"><strong>Total</strong></td><td style="text-align:right"><strong>{{Invoice.TotalAmount | currency}}</strong></td></tr>
          <tr><td colspan="2">Less agent commission</td><td style="text-align:right">{{Invoice.AgentCommission | currency}}</td></tr>
          <tr><td colspan="2"><strong>Net amount due</strong></td><td style="text-align:right"><strong>{{Invoice.NetAmountDue | currency}}</strong></td></tr>
          <tr><td colspan="2">Paid to date</td><td style="text-align:right">{{Invoice.AmountPaid | currency}}</td></tr>
        </table>
        <p>Please reference invoice {{Invoice.Number}} and policy {{PolicyNumber}} with your payment.</p>
        """;
}
