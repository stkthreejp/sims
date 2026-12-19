using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using DomainInvoiceLine = SIMS.Domain.Entities.Accounting.InvoiceLine;

namespace SIMS.Application.Services;

public class InvoicingService : IInvoicingService
{
    private readonly IServiceProvider _sp;
    private readonly IFeeCalculationService _feeCalc;
    private readonly ILedgerService _ledger;

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public InvoicingService(IServiceProvider sp, IFeeCalculationService feeCalc, ILedgerService ledger)
    {
        _sp = sp;
        _feeCalc = feeCalc;
        _ledger = ledger;
    }

    public async Task<Result<InvoiceDetailDto>> BindAsync(
        CreateInvoiceRequest req, Guid userId, CancellationToken ct = default)
    {
        var ctx = new PolicyContext(
            req.EffectiveDate, req.GrossPremium, req.StateCode,
            req.IsEndorsement, req.IsFilingState,
            req.CarrierId,
            req.CompanyId, req.ProducerId, req.LineOfBusiness,
            req.City, req.LicenseType, req.LocationCount, req.VehicleCount,
            TransactionType: string.IsNullOrWhiteSpace(req.TransactionType) ? "NewBusiness" : req.TransactionType,
            IsFlatCancellation: req.IsFlatCancellation,
            ProgramConfigurationId: req.ProgramConfigurationId);

        var calcResult = await _feeCalc.CalculateAsync(ctx, ct);

        var db = Db;

        var arAccount = await db.Set<LedgerAccount>()
            .FirstOrDefaultAsync(a => a.InternalCode == "1200" && a.TenantId == 1, ct);
        var carrierApAccount = await db.Set<LedgerAccount>()
            .FirstOrDefaultAsync(a => a.InternalCode == "2100" && a.TenantId == 1, ct);
        var commissionAccount = await db.Set<LedgerAccount>()
            .FirstOrDefaultAsync(a => a.InternalCode == "4100" && a.TenantId == 1, ct);
        var agentCommExpAccount = await db.Set<LedgerAccount>()
            .FirstOrDefaultAsync(a => a.InternalCode == "5100" && a.TenantId == 1, ct);

        if (arAccount == null || carrierApAccount == null || commissionAccount == null || agentCommExpAccount == null)
            return Result<InvoiceDetailDto>.Failure("MISSING_GL_ACCOUNTS",
                "Required GL accounts (1200 AR, 2100 Carrier AP, 4100 Commission Revenue, 5100 Commission Expense) not found");

        // Resolve carrier name for payable
        Guid? carrierId = null;
        string payeeName = "Carrier";

        // Load quote for commission rates (rates are stamped at quote creation; override rates take precedence)
        Quote? quote = null;
        var policyVersionId = req.PolicyVersionId;
        if (req.PolicyTransactionId.HasValue)
        {
            var txn = await db.Set<PolicyTransaction>()
                .Include(pt => pt.Policy).ThenInclude(p => p.BoundQuote)
                .Where(pt => pt.Id == req.PolicyTransactionId.Value)
                .FirstOrDefaultAsync(ct);

            if (txn != null)
            {
                policyVersionId ??= txn.ResultingPolicyVersionId;
                quote = txn.Policy?.BoundQuote;
                carrierId = txn.Policy?.CarrierId;
                if (carrierId.HasValue)
                {
                    var name = await db.Set<Carrier>()
                        .Where(c => c.Id == carrierId.Value)
                        .Select(c => c.Name)
                        .FirstOrDefaultAsync(ct);
                    if (name != null) payeeName = name;
                }
            }
        }

        // Use rates from the quote (override rates if a give-back was applied, otherwise schedule rates)
        decimal grossForCommission = req.GrossPremium;
        decimal carrierCommRate = 0;
        decimal smmRetentionRate = 0;
        decimal agentCommRate = 0;

        if (quote != null)
        {
            carrierCommRate = quote.EffectiveCarrierRate;
            smmRetentionRate = quote.EffectiveSMMRate;
            agentCommRate = quote.EffectiveAgentRate;
        }

        decimal commissionAmount = Math.Round(grossForCommission * carrierCommRate, 2, MidpointRounding.AwayFromZero);
        decimal agentCommissionAmount = Math.Round(grossForCommission * agentCommRate, 2, MidpointRounding.AwayFromZero);

        var invoiceDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var seq = await NextSequenceValueAsync(db, "invoice_number_seq", ct);
        // Return premium posts as a credit note (WS11): same sequence, CR- prefix.
        var invoiceNumber = req.GrossPremium < 0
            ? $"CR-{invoiceDate.Year}-{seq:D5}"
            : $"INV-{invoiceDate.Year}-{seq:D5}";

        var totalFees = calcResult.Lines.Sum(l => l.Amount);
        var totalAmount = req.GrossPremium + totalFees;

        var invoice = new Invoice
        {
            InvoiceNumber = invoiceNumber,
            PolicyTransactionId = req.PolicyTransactionId,
            PolicyVersionId = policyVersionId,
            EffectiveDate = req.EffectiveDate,
            InvoiceDate = invoiceDate,
            GrossPremium = req.GrossPremium,
            CommissionAmount = commissionAmount,
            AgentCommissionAmount = agentCommissionAmount,
            TotalFees = totalFees,
            TotalAmount = totalAmount,
            Status = "Posted",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Lines = calcResult.Lines.Select(l => new DomainInvoiceLine
            {
                FeeRuleVersionId = l.FeeRuleVersionId,
                FeeCode = l.FeeCode,
                FeeDisplayName = l.FeeDisplayName,
                FeeCategory = l.FeeCategory,
                Amount = l.Amount,
                IsTaxable = l.IsTaxable,
                LedgerAccountId = l.LedgerAccountId,
                PayableRouting = l.PayableRouting,
                PayablePayeeId = l.PayablePayeeId
            }).ToList()
        };

        await using var dbTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        db.Set<Invoice>().Add(invoice);
        await db.SaveChangesAsync(ct);

        var txnId = await _ledger.PostInvoiceAsync(
            invoice, arAccount.Id, carrierApAccount.Id,
            commissionAccount.Id, agentCommExpAccount.Id, userId, ct);

        invoice.LedgerTransactionId = txnId;
        await db.SaveChangesAsync(ct);

        // Carrier payable is net of total carrier commission (SMM retains commission before remitting).
        // A return premium books a negative payable: a debit against the carrier that nets
        // off the next remittance, with the commission charged back at the rate it was paid.
        if (invoice.GrossPremium != 0)
        {
            db.Set<Payable>().Add(new Payable
            {
                TenantId = 1,
                InvoiceId = invoice.Id,
                CarrierId = carrierId,
                PayeeName = payeeName,
                GlAccountId = carrierApAccount.Id,
                Amount = invoice.GrossPremium - commissionAmount,
                PaidAmount = 0,
                InvoiceDate = invoice.InvoiceDate,
                DueDate = invoice.InvoiceDate.AddDays(30),
                Status = "Open",
                CreatedBy = userId,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }

        var payableFeeLines = invoice.Lines
            .Where(l => l.Amount != 0 && l.PayableRouting is "Company" or "Entity")
            .ToList();
        if (payableFeeLines.Count > 0)
        {
            var payeeIds = payableFeeLines
                .Where(l => l.PayableRouting == "Entity" && l.PayablePayeeId.HasValue)
                .Select(l => l.PayablePayeeId!.Value)
                .Distinct()
                .ToList();
            var payees = payeeIds.Count == 0
                ? new Dictionary<long, Payee>()
                : await db.Set<Payee>().Where(p => payeeIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

            foreach (var line in payableFeeLines)
            {
                string linePayeeName;
                Guid? lineCarrierId = null;
                long? linePayeeId = null;
                if (line.PayableRouting == "Company")
                {
                    linePayeeName = payeeName;
                    lineCarrierId = carrierId;
                }
                else if (line.PayablePayeeId.HasValue && payees.TryGetValue(line.PayablePayeeId.Value, out var payee))
                {
                    linePayeeName = payee.Name;
                    linePayeeId = payee.Id;
                }
                else
                {
                    linePayeeName = line.FeeDisplayName;
                }

                db.Set<Payable>().Add(new Payable
                {
                    TenantId = 1,
                    InvoiceId = invoice.Id,
                    CarrierId = lineCarrierId,
                    PayeeId = linePayeeId,
                    PayeeName = linePayeeName,
                    GlAccountId = line.LedgerAccountId,
                    Amount = line.Amount,
                    PaidAmount = 0,
                    InvoiceDate = invoice.InvoiceDate,
                    DueDate = invoice.InvoiceDate.AddDays(30),
                    Status = "Open",
                    CreatedBy = userId,
                    CreatedAt = DateTime.UtcNow
                });
            }

            await db.SaveChangesAsync(ct);
        }

        if (dbTransaction != null)
            await dbTransaction.CommitAsync(ct);

        await WorkflowBillingEvents.InvoiceCreatedAsync(_sp, invoice);

        return Result<InvoiceDetailDto>.Success(await LoadDetailAsync(invoice.Id, ct));
    }

    public async Task<Result<decimal>> ApplyCreditNotesAsync(
        Guid creditTransactionId, long invoiceId, string reason, Guid userId, CancellationToken ct = default)
    {
        var db = Db;
        var invoice = await db.Set<Invoice>().FirstOrDefaultAsync(i => i.Id == invoiceId && i.TenantId == 1, ct);
        if (invoice == null)
            return Result<decimal>.Failure("INVOICE_NOT_FOUND", $"Invoice {invoiceId} not found");
        if (invoice.Status is not ("Posted" or "PartiallyPaid") || invoice.TotalAmount <= 0)
            return Result<decimal>.Success(0m);

        var credits = await db.Set<Invoice>()
            .Where(i => i.TenantId == 1
                && i.PolicyTransactionId == creditTransactionId
                && i.TotalAmount < 0
                && (i.Status == "Posted" || i.Status == "PartiallyPaid"))
            .OrderBy(i => i.Id)
            .ToListAsync(ct);
        if (credits.Count == 0)
            return Result<decimal>.Success(0m);

        var invoicePayables = await db.Set<Payable>()
            .Where(p => p.InvoiceId == invoice.Id && (p.Status == "Open" || p.Status == "PartiallyPaid"))
            .ToListAsync(ct);

        var totalApplied = 0m;
        foreach (var credit in credits)
        {
            var invoiceOpen = invoice.TotalAmount - invoice.ClearedAmount;
            var creditOpen = -(credit.TotalAmount - credit.ClearedAmount);
            var amount = Math.Min(invoiceOpen, creditOpen);
            if (amount <= 0.005m) continue;

            invoice.ClearedAmount += amount;
            invoice.Status = invoice.ClearedAmount >= invoice.TotalAmount - 0.005m ? "Paid" : "PartiallyPaid";
            credit.ClearedAmount -= amount;
            credit.Status = credit.ClearedAmount <= credit.TotalAmount + 0.005m ? "Paid" : "PartiallyPaid";

            // The payables mirror each other too (carrier net premium, taxes): settle matching pairs
            // in the same proportion so no zero-sum remittance is left to disburse.
            var ratio = amount / invoice.TotalAmount;
            var creditPayables = await db.Set<Payable>()
                .Where(p => p.InvoiceId == credit.Id && (p.Status == "Open" || p.Status == "PartiallyPaid"))
                .ToListAsync(ct);
            foreach (var creditPayable in creditPayables)
            {
                var match = invoicePayables.FirstOrDefault(p =>
                    p.GlAccountId == creditPayable.GlAccountId
                    && p.CarrierId == creditPayable.CarrierId
                    && p.PayeeId == creditPayable.PayeeId
                    && p.PayeeName == creditPayable.PayeeName
                    && p.Amount - p.PaidAmount > 0);
                if (match == null) continue;
                var offset = Math.Min(
                    Math.Min(match.Amount - match.PaidAmount, -(creditPayable.Amount - creditPayable.PaidAmount)),
                    Math.Round(match.Amount * ratio, 2, MidpointRounding.AwayFromZero));
                if (offset <= 0) continue;
                match.PaidAmount += offset;
                match.Status = match.PaidAmount >= match.Amount - 0.005m ? "Paid" : "PartiallyPaid";
                creditPayable.PaidAmount -= offset;
                creditPayable.Status = creditPayable.PaidAmount <= creditPayable.Amount + 0.005m ? "Paid" : "PartiallyPaid";
            }

            db.Set<CreditNoteApplication>().Add(new CreditNoteApplication
            {
                TenantId = 1,
                CreditInvoiceId = credit.Id,
                InvoiceId = invoice.Id,
                Amount = amount,
                Reason = reason.Length > 200 ? reason[..200] : reason,
                CreatedBy = userId,
                CreatedAt = DateTime.UtcNow,
            });
            totalApplied += amount;
        }

        await db.SaveChangesAsync(ct);
        return Result<decimal>.Success(totalApplied);
    }

    public Task<IReadOnlyList<InvoiceSummaryDto>> GetInvoicesAsync(CancellationToken ct = default)
        => GetInvoicesAsync(null, ct);

    public async Task<IReadOnlyList<InvoiceSummaryDto>> GetInvoicesAsync(Guid? policyId, CancellationToken ct = default)
    {
        var rows = await (
            from invoice in Db.Set<Invoice>()
            join txn in Db.Set<PolicyTransaction>() on invoice.PolicyTransactionId equals txn.Id into txnGroup
            from txn in txnGroup.DefaultIfEmpty()
            join version in Db.Set<PolicyVersion>() on invoice.PolicyVersionId equals version.Id into versionGroup
            from version in versionGroup.DefaultIfEmpty()
            where policyId == null
                || (txn != null && txn.PolicyId == policyId)
                || (version != null && version.PolicyId == policyId)
            orderby invoice.InvoiceDate descending, invoice.Id descending
            select new { invoice, txn, version }
        ).ToListAsync(ct);

        return rows
            .Select(row => MapSummary(row.invoice, row.txn, row.version))
            .ToList();
    }

    public async Task<Result<InvoiceDetailDto>> GetInvoiceAsync(long id, CancellationToken ct = default)
    {
        var exists = await Db.Set<Invoice>().AnyAsync(i => i.Id == id, ct);
        if (!exists)
            return Result<InvoiceDetailDto>.Failure("NOT_FOUND", $"Invoice {id} not found");

        return Result<InvoiceDetailDto>.Success(await LoadDetailAsync(id, ct));
    }

    private async Task<InvoiceDetailDto> LoadDetailAsync(long id, CancellationToken ct)
    {
        var db = Db;

        var invoice = await db.Set<Invoice>()
            .Include(i => i.Lines)
                .ThenInclude(l => l.LedgerAccount)
            .FirstAsync(i => i.Id == id, ct);

        var transaction = invoice.PolicyTransactionId.HasValue
            ? await db.Set<PolicyTransaction>().FirstOrDefaultAsync(t => t.Id == invoice.PolicyTransactionId.Value, ct)
            : null;
        var version = invoice.PolicyVersionId.HasValue
            ? await db.Set<PolicyVersion>().FirstOrDefaultAsync(v => v.Id == invoice.PolicyVersionId.Value, ct)
            : null;

        var ledgerRows = await db.Set<LedgerTransaction>()
            .Include(t => t.Account)
            .Where(t => t.TransactionId == invoice.LedgerTransactionId)
            .OrderBy(t => t.Id)
            .ToListAsync(ct);

        return new InvoiceDetailDto(
            invoice.Id,
            invoice.InvoiceNumber,
            invoice.InvoiceDate,
            invoice.EffectiveDate,
            invoice.GrossPremium,
            invoice.TotalFees,
            invoice.TotalAmount,
            invoice.TotalAmount - invoice.ClearedAmount,
            invoice.InvoiceDate.AddDays(30),
            invoice.Status,
            invoice.PolicyTransactionId,
            transaction?.TransactionNumber,
            transaction?.TransactionType,
            invoice.PolicyVersionId,
            version?.VersionNumber,
            invoice.LedgerTransactionId,
            invoice.Lines
                .OrderBy(l => l.Id)
                .Select(l => new InvoiceLineDto(
                    l.Id,
                    l.FeeCode,
                    l.FeeDisplayName,
                    l.FeeCategory,
                    l.Amount,
                    l.IsTaxable,
                    l.LedgerAccount.InternalCode,
                    l.LedgerAccount.ExternalLabel))
                .ToList(),
            ledgerRows.Select(t => new LedgerEntryDto(
                t.Id,
                t.Account.InternalCode,
                t.Account.ExternalLabel,
                t.Debit,
                t.Credit,
                t.Memo))
                .ToList()
        );
    }

    private static async Task<long> NextSequenceValueAsync(DbContext db, string sequenceName, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await db.Database.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT nextval('{sequenceName}')";
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private static InvoiceSummaryDto MapSummary(Invoice invoice, PolicyTransaction? transaction, PolicyVersion? version) => new(
        invoice.Id,
        invoice.InvoiceNumber,
        invoice.InvoiceDate,
        invoice.EffectiveDate,
        invoice.GrossPremium,
        invoice.TotalFees,
        invoice.TotalAmount,
        invoice.TotalAmount - invoice.ClearedAmount,
        invoice.InvoiceDate.AddDays(30),
        invoice.Status,
        invoice.PolicyTransactionId,
        transaction?.TransactionNumber,
        transaction?.TransactionType,
        invoice.PolicyVersionId,
        version?.VersionNumber);
}
