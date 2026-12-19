using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SIMS.Application.DTOs.Accounting;
using SIMS.Application.Interfaces.Services;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class InvoicingProgramScopeTests
{
    [Fact]
    public async Task BindAsync_UsesProgramScopedFeeRulesWhenProgramIsProvided()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        var program = new ProgramConfiguration { Name = "Longleaf", Code = "LONGLEAF", IsActive = true };
        var fee = new FeeDefinition
        {
            Code = "MGA",
            DisplayName = "MGA Fee",
            FeeCategory = "PolicyFee",
            IsTaxable = false,
            CalculationOrder = 100,
            LedgerAccountId = 4200,
        };
        db.AddRange(program, fee);
        await db.SaveChangesAsync();

        db.AddRange(
            BuildFlatFeeRule(fee.Id, null, 25m),
            BuildFlatFeeRule(fee.Id, program.Id, 75m));
        await db.SaveChangesAsync();

        var service = new InvoicingService(
            new TestServiceProvider(db),
            new FeeCalculationService(new TestServiceProvider(db)),
            new RecordingLedgerService());

        var result = await service.BindAsync(BuildInvoiceRequest(program.Id), Guid.NewGuid());

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal("MGA", line.FeeCode);
        Assert.Equal(75m, line.Amount);
        Assert.Equal(75m, result.Value.TotalFees);
    }

    [Fact]
    public async Task BindAsync_CreatesEntityFeePayableForConfiguredPayee()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        var program = new ProgramConfiguration { Name = "Longleaf", Code = "LONGLEAF", IsActive = true };
        var payee = new Payee { Id = 91, Name = "MS Surplus Lines Office", PayeeType = "State", IsActive = true };
        var fee = new FeeDefinition
        {
            Code = "MS_SL",
            DisplayName = "MS Surplus Lines Fee",
            FeeCategory = "PolicyFee",
            IsTaxable = false,
            CalculationOrder = 100,
            LedgerAccountId = 4200,
        };
        db.AddRange(program, payee, fee);
        await db.SaveChangesAsync();

        var rule = BuildFlatFeeRule(fee.Id, program.Id, 75m);
        rule.PayableRouting = "Entity";
        rule.PayablePayeeId = payee.Id;
        db.Add(rule);
        await db.SaveChangesAsync();
        var service = new InvoicingService(
            new TestServiceProvider(db),
            new FeeCalculationService(new TestServiceProvider(db)),
            new RecordingLedgerService());

        var result = await service.BindAsync(BuildInvoiceRequest(program.Id), Guid.NewGuid());

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var entityPayable = await db.Set<Payable>().SingleAsync(p => p.PayeeId == payee.Id);
        Assert.Null(entityPayable.CarrierId);
        Assert.Equal("MS Surplus Lines Office", entityPayable.PayeeName);
        Assert.Equal(75m, entityPayable.Amount);
        Assert.Equal(4200, entityPayable.GlAccountId);
    }

    [Fact]
    public async Task BindAsync_ReturnPremiumPostsBalancedCreditNoteReversingOnlyGovernmentCharges()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        var (policyFee, slTax, stamping) = await SeedReturnFeesAsync(db);
        var service = new InvoicingService(
            new TestServiceProvider(db),
            new FeeCalculationService(new TestServiceProvider(db)),
            new LedgerService(new TestServiceProvider(db)));

        var request = BuildInvoiceRequest(null) with
        {
            GrossPremium = -500m,
            TransactionType = "Cancellation",
        };
        var result = await service.BindAsync(request, Guid.NewGuid());

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var invoice = result.Value!;
        Assert.StartsWith("CR-", invoice.InvoiceNumber);
        Assert.Equal(-500m, invoice.GrossPremium);
        Assert.DoesNotContain(invoice.Lines, l => l.FeeCode == policyFee.Code);
        Assert.Equal(-20m, Assert.Single(invoice.Lines, l => l.FeeCode == slTax.Code).Amount);
        Assert.Equal(-0.75m, Assert.Single(invoice.Lines, l => l.FeeCode == stamping.Code).Amount);
        Assert.Equal(-520.75m, invoice.TotalAmount);

        var ledger = await db.Set<LedgerTransaction>().ToListAsync();
        Assert.Equal(ledger.Sum(r => r.Debit), ledger.Sum(r => r.Credit));
        Assert.All(ledger, r => Assert.True(r.Debit >= 0 && r.Credit >= 0));
        Assert.Equal(520.75m, ledger.Single(r => r.AccountId == 1200).Credit);
        Assert.Equal(500m, ledger.Single(r => r.AccountId == 2100).Debit);

        var carrierPayable = await db.Set<Payable>().SingleAsync(p => p.GlAccountId == 2100);
        Assert.Equal(-500m, carrierPayable.Amount);
    }

    [Fact]
    public async Task BindAsync_ReinstatementRechargesGovernmentChargesButNotFullyEarnedFees()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        var (policyFee, slTax, stamping) = await SeedReturnFeesAsync(db);
        var service = new InvoicingService(
            new TestServiceProvider(db),
            new FeeCalculationService(new TestServiceProvider(db)),
            new LedgerService(new TestServiceProvider(db)));

        var result = await service.BindAsync(
            BuildInvoiceRequest(null) with { GrossPremium = 500m, TransactionType = "Reinstatement" },
            Guid.NewGuid());

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.StartsWith("INV-", result.Value!.InvoiceNumber);
        Assert.DoesNotContain(result.Value.Lines, l => l.FeeCode == policyFee.Code);
        Assert.Equal(20m, Assert.Single(result.Value.Lines, l => l.FeeCode == slTax.Code).Amount);
        Assert.Equal(0.75m, Assert.Single(result.Value.Lines, l => l.FeeCode == stamping.Code).Amount);
    }

    [Fact]
    public async Task ApplyCreditNotes_OffsetsCancellationCreditAgainstReinstatementInvoiceAndPayables()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        await SeedReturnFeesAsync(db);
        var service = new InvoicingService(
            new TestServiceProvider(db),
            new FeeCalculationService(new TestServiceProvider(db)),
            new LedgerService(new TestServiceProvider(db)));
        var cancellationTxnId = Guid.NewGuid();

        var credit = await service.BindAsync(BuildInvoiceRequest(null) with
        {
            GrossPremium = -500m,
            TransactionType = "Cancellation",
            PolicyTransactionId = cancellationTxnId,
        }, Guid.NewGuid());
        var reinstatement = await service.BindAsync(BuildInvoiceRequest(null) with
        {
            GrossPremium = 500m,
            TransactionType = "Reinstatement",
            PolicyTransactionId = Guid.NewGuid(),
        }, Guid.NewGuid());
        Assert.True(credit.IsSuccess, credit.ErrorMessage);
        Assert.True(reinstatement.IsSuccess, reinstatement.ErrorMessage);
        var ledgerRowsBefore = await db.Set<LedgerTransaction>().CountAsync();

        var applied = await service.ApplyCreditNotesAsync(cancellationTxnId, reinstatement.Value!.Id, "Reinstatement TXN-1", Guid.NewGuid());

        Assert.True(applied.IsSuccess, applied.ErrorMessage);
        Assert.Equal(520.75m, applied.Value);
        var creditInvoice = await db.Set<Invoice>().SingleAsync(i => i.Id == credit.Value!.Id);
        var newInvoice = await db.Set<Invoice>().SingleAsync(i => i.Id == reinstatement.Value.Id);
        Assert.Equal("Paid", creditInvoice.Status);
        Assert.Equal("Paid", newInvoice.Status);
        Assert.Equal(0m, creditInvoice.TotalAmount - creditInvoice.ClearedAmount);
        Assert.Equal(0m, newInvoice.TotalAmount - newInvoice.ClearedAmount);
        Assert.All(await db.Set<Payable>().ToListAsync(), p =>
        {
            Assert.Equal("Paid", p.Status);
            Assert.Equal(p.Amount, p.PaidAmount);
        });
        var application = await db.Set<CreditNoteApplication>().SingleAsync();
        Assert.Equal(520.75m, application.Amount);
        Assert.Equal(ledgerRowsBefore, await db.Set<LedgerTransaction>().CountAsync());

        var again = await service.ApplyCreditNotesAsync(cancellationTxnId, reinstatement.Value.Id, "again", Guid.NewGuid());
        Assert.Equal(0m, again.Value);
    }

    [Fact]
    public async Task FeeCalculation_ReturnSkipsMinimumsAndMirrorsCaps()
    {
        await using var connection = await OpenSqliteAsync();
        await using var db = await CreateSqliteDbAsync(connection);
        SeedLedgerAccounts(db);
        var tax = new FeeDefinition { Code = "SLT", DisplayName = "SL Tax", FeeCategory = "Tax", IsTaxable = false, CalculationOrder = 200, LedgerAccountId = 4200 };
        db.Add(tax);
        await db.SaveChangesAsync();
        var rule = BuildFlatFeeRule(tax.Id, null, 0m);
        rule.CalcType = "Percent";
        rule.FlatAmount = null;
        rule.PercentRate = 0.04m;
        rule.MinimumAmount = 100m;
        rule.MaxAmount = 30m;
        db.Add(rule);
        await db.SaveChangesAsync();
        var fees = new FeeCalculationService(new TestServiceProvider(db));
        var ctx = new PolicyContext(new DateOnly(2026, 6, 1), -1000m, "TX", false, true, null, null, null, "InlandMarine", null, "Non-Admitted",
            TransactionType: "Cancellation");

        var result = await fees.CalculateAsync(ctx);

        // 4% of 1000 = 40, capped at 30, no $100 minimum on a return.
        Assert.Equal(-30m, Assert.Single(result.Lines).Amount);
    }

    private static async Task<(FeeDefinition PolicyFee, FeeDefinition SlTax, FeeDefinition Stamping)> SeedReturnFeesAsync(ApplicationDbContext db)
    {
        var policyFee = new FeeDefinition { Code = "POLFEE", DisplayName = "Policy Fee", FeeCategory = "PolicyFee", IsTaxable = true, CalculationOrder = 100, LedgerAccountId = 4200 };
        var slTax = new FeeDefinition { Code = "SLT", DisplayName = "SL Tax", FeeCategory = "Tax", IsTaxable = false, CalculationOrder = 200, LedgerAccountId = 4200 };
        var stamping = new FeeDefinition { Code = "STAMP", DisplayName = "Stamping Fee", FeeCategory = "StampingFee", IsTaxable = false, CalculationOrder = 300, LedgerAccountId = 4200 };
        db.AddRange(policyFee, slTax, stamping);
        await db.SaveChangesAsync();

        var taxRule = BuildFlatFeeRule(slTax.Id, null, 0m);
        taxRule.CalcType = "Percent";
        taxRule.FlatAmount = null;
        taxRule.PercentRate = 0.04m;
        taxRule.PayableRouting = "Company";
        var stampRule = BuildFlatFeeRule(stamping.Id, null, 0m);
        stampRule.CalcType = "Percent";
        stampRule.FlatAmount = null;
        stampRule.PercentRate = 0.0015m;
        db.AddRange(BuildFlatFeeRule(policyFee.Id, null, 150m), taxRule, stampRule);
        await db.SaveChangesAsync();
        return (policyFee, slTax, stamping);
    }

    private static CreateInvoiceRequest BuildInvoiceRequest(Guid? programId) =>
        new(
            EffectiveDate: new DateOnly(2026, 1, 1),
            GrossPremium: 1000m,
            StateCode: "TX",
            IsEndorsement: false,
            IsFilingState: true,
            CarrierId: null,
            CompanyId: null,
            ProducerId: null,
            LineOfBusiness: "InlandMarine",
            City: null,
            LicenseType: "Non-Admitted",
            ProgramConfigurationId: programId);

    private static FeeRuleVersion BuildFlatFeeRule(long feeDefinitionId, Guid? programId, decimal flatAmount) =>
        new()
        {
            FeeDefinitionId = feeDefinitionId,
            ProgramConfigurationId = programId,
            EffectiveDate = new DateOnly(2026, 1, 1),
            CalcType = "Flat",
            FlatAmount = flatAmount,
            SendToAccounting = true,
            ApplyAutomatically = true,
            InstallmentBehavior = "PerInstallment",
            RoundingMode = "NearestCent",
            PayableRouting = "NotPayable",
            CreatedBy = Guid.NewGuid(),
        };

    private static void SeedLedgerAccounts(ApplicationDbContext db)
    {
        db.AddRange(
            new LedgerAccount { Id = 1200, InternalCode = "1200", ExternalLabel = "Accounts Receivable", AccountType = "Asset", IsActive = true },
            new LedgerAccount { Id = 2100, InternalCode = "2100", ExternalLabel = "Carrier Payable", AccountType = "Liability", IsActive = true },
            new LedgerAccount { Id = 4100, InternalCode = "4100", ExternalLabel = "Commission Revenue", AccountType = "Revenue", IsActive = true },
            new LedgerAccount { Id = 4200, InternalCode = "4200", ExternalLabel = "Policy Fee Revenue", AccountType = "Revenue", IsActive = true },
            new LedgerAccount { Id = 5100, InternalCode = "5100", ExternalLabel = "Commission Expense", AccountType = "Expense", IsActive = true });
    }

    private static async Task<SqliteConnection> OpenSqliteAsync()
    {
        var connection = new SqliteConnection("Filename=:memory:");
        await connection.OpenAsync();
        long seq = 0;
        connection.CreateFunction("nextval", (string _) => ++seq);
        return connection;
    }

    private static async Task<ApplicationDbContext> CreateSqliteDbAsync(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new SqliteInvoicingDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private sealed class SqliteInvoicingDbContext(DbContextOptions<ApplicationDbContext> options)
        : ApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            RemoveNpgsqlAnnotations(builder.Model);
            foreach (var entity in builder.Model.GetEntityTypes())
            {
                RemoveNpgsqlAnnotations(entity);
                foreach (var property in entity.GetProperties())
                {
                    RemoveNpgsqlAnnotations(property);
                    NormalizeSqliteProperty(property);
                }
                foreach (var key in entity.GetKeys())
                    RemoveNpgsqlAnnotations(key);
                foreach (var index in entity.GetIndexes())
                {
                    RemoveNpgsqlAnnotations(index);
                    index.SetFilter(null);
                }
                foreach (var fk in entity.GetForeignKeys())
                    RemoveNpgsqlAnnotations(fk);
            }
        }

        private static void RemoveNpgsqlAnnotations(IMutableAnnotatable annotatable)
        {
            foreach (var a in annotatable.GetAnnotations()
                .Where(a => a.Name.StartsWith("Npgsql:", StringComparison.Ordinal))
                .ToList())
                annotatable.RemoveAnnotation(a.Name);
        }

        private static void NormalizeSqliteProperty(IMutableProperty property)
        {
            if (property.GetColumnType() is "jsonb" or "text[]")
                property.SetColumnType("TEXT");
            if (property.GetDefaultValueSql()?.Contains("::", StringComparison.Ordinal) == true)
                property.SetDefaultValueSql(null);
        }
    }

    private sealed class TestServiceProvider(DbContext db) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(DbContext) ? db : null;
    }

    private sealed class RecordingLedgerService : ILedgerService
    {
        public Task<Guid> PostInvoiceAsync(
            Invoice invoice,
            int arAccountId,
            int carrierApAccountId,
            int commissionAccountId,
            int agentCommissionExpenseAccountId,
            Guid userId,
            CancellationToken ct = default)
            => Task.FromResult(Guid.NewGuid());

        public Task<Guid> PostReceiptAsync(
            Receipt receipt,
            int trustAccountId,
            int unappliedCashAccountId,
            Guid userId,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Guid> PostCashApplicationAsync(
            Receipt receipt,
            Invoice invoice,
            decimal grossApplied,
            decimal commissionAmount,
            int unappliedCashAccountId,
            int commissionExpenseAccountId,
            int arAccountId,
            Guid userId,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Guid> PostDisbursementAsync(
            Disbursement disbursementWithLines,
            int trustAccountId,
            Guid userId,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Guid> PostDistributionSweepAsync(
            CashMovementInstruction instruction,
            int trustAccountId,
            Guid userId,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Guid> ReverseTransactionGroupAsync(
            Guid transactionId,
            string voidReason,
            Guid userId,
            DateOnly effectiveDate,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
