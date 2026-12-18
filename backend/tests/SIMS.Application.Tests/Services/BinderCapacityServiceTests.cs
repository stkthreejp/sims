using Microsoft.EntityFrameworkCore;
using SIMS.Application.DTOs.BinderCapacity;
using SIMS.Application.Security;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Data;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class BinderCapacityServiceTests
{
    private static readonly DateOnly PeriodStart = new(2027, 1, 1);
    private static readonly DateOnly PeriodEnd = new(2027, 12, 31);

    [Fact]
    public async Task Utilization_SumsPostedInvoicesNetOfReturns_AndIgnoresOtherBusiness()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        var otherCarrier = new Carrier { Name = "Other", IsActive = true };
        db.Add(otherCarrier);
        await db.SaveChangesAsync();

        var policy = await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 40_000m);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", -5_000m, policy: policy);     // return premium
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 3, 1), "GA", 9_000m, status: "Voided");    // voided
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2026, 12, 31), "GA", 7_000m);                   // prior binder period
        await SeedInvoiceAsync(db, program, otherCarrier, new DateOnly(2027, 4, 1), "GA", 11_000m);               // other carrier
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 5, 1), "AL", 10_000m);
        var service = CreateService(db);

        var aggregate = await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));
        var gaCap = await service.CreateAsync(Request(lob.Id, premiumLimit: 50_000m, stateCode: "ga"));

        Assert.True(aggregate.IsSuccess, aggregate.ErrorMessage);
        Assert.Equal(45_000m, aggregate.Value!.WrittenPremium);
        Assert.Equal(2, aggregate.Value.PolicyCount);
        Assert.Equal(45m, aggregate.Value.UtilizationPercent);
        Assert.Equal(BinderCapacityStatus.Ok, aggregate.Value.Status);

        Assert.True(gaCap.IsSuccess, gaCap.ErrorMessage);
        Assert.Equal("GA", gaCap.Value!.StateCode);
        Assert.Equal(35_000m, gaCap.Value.WrittenPremium);
        Assert.Equal(15_000m, gaCap.Value.RemainingPremium);
    }

    [Fact]
    public async Task Utilization_NetOfCommissionBasis_SubtractsCommission()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 10_000m, commission: 2_500m);
        var service = CreateService(db);

        var result = await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m) with { PremiumBasis = BinderCapacityPremiumBasis.NetOfCommission });

        Assert.Equal(7_500m, result.Value!.WrittenPremium);
    }

    [Theory]
    [InlineData(84_999, BinderCapacityStatus.Ok)]
    [InlineData(85_000, BinderCapacityStatus.Warning)]
    [InlineData(100_000, BinderCapacityStatus.Warning)]
    [InlineData(100_001, BinderCapacityStatus.OverLimit)]
    public void StatusFor_UsesWarnAndBlockThresholds(int written, BinderCapacityStatus expected)
    {
        var limit = new BinderCapacityLimit { PremiumLimit = 100_000m, WarnAtPercent = 85m, BlockAtPercent = 100m };
        Assert.Equal(expected, BinderCapacityService.StatusFor(written, limit));
    }

    [Fact]
    public async Task CheckQuote_ProjectsQuotePremiumAgainstMatchingLimits()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 80_000m);
        var service = CreateService(db);
        await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));
        await service.CreateAsync(Request(lob.Id, premiumLimit: 10_000m, stateCode: "AL"));   // other state: not applicable
        var quote = await SeedQuoteAsync(db, program, carrier, "GA", 10_000m);

        var result = await service.CheckQuoteAsync(quote.Id, new DateOnly(2027, 6, 1));

        Assert.True(result.IsSuccess);
        var check = result.Value!;
        var impact = Assert.Single(check.Limits);
        Assert.Equal(90_000m, impact.ProjectedWrittenPremium);
        Assert.Equal(90m, impact.ProjectedUtilizationPercent);
        Assert.Equal(BinderCapacityStatus.Warning, check.OverallStatus);
        Assert.False(check.RequiresAuthorityApproval);
        Assert.Contains("90%", check.Message);
    }

    [Fact]
    public async Task CheckQuote_OutsideBinderPeriod_HasNoLimits()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        var service = CreateService(db);
        await service.CreateAsync(Request(lob.Id, premiumLimit: 1_000m));
        var quote = await SeedQuoteAsync(db, program, carrier, "GA", 10_000m);

        var result = await service.CheckQuoteAsync(quote.Id, new DateOnly(2028, 1, 1));

        Assert.Empty(result.Value!.Limits);
        Assert.Equal(BinderCapacityStatus.Ok, result.Value.OverallStatus);
    }

    [Fact]
    public async Task EnsureBindCapacity_OverLimit_RefersToAuthorityQueue()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 95_000m);
        var service = CreateService(db);
        await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));
        var quote = await SeedQuoteAsync(db, program, carrier, "GA", 10_000m);

        var result = await service.EnsureBindCapacityAsync(quote.Id, new DateOnly(2027, 6, 1), Array.Empty<string>(), Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal("BINDER_CAPACITY_EXCEEDED", result.ErrorCode);
        var approval = await db.AuthorityApprovalRequests.SingleAsync();
        Assert.Equal(AuthorityApprovalStatus.Pending, approval.Status);
        Assert.Equal(BinderCapacityService.BindActionCode, approval.ActionCode);
        Assert.Equal(quote.Id, approval.TargetId);
    }

    [Fact]
    public async Task EnsureBindCapacity_OverLimit_PassesWithAuthorityPermission()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 95_000m);
        var service = CreateService(db);
        await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));
        var quote = await SeedQuoteAsync(db, program, carrier, "GA", 10_000m);

        var result = await service.EnsureBindCapacityAsync(
            quote.Id, new DateOnly(2027, 6, 1), [AppPermissions.UnderwritingAuthorityApprove], Guid.NewGuid());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task EnsureBindCapacity_WarningOrNoLimit_DoesNotBlock()
    {
        await using var db = CreateDb();
        var (program, carrier, lob) = await SeedSetupAsync(db);
        await SeedInvoiceAsync(db, program, carrier, new DateOnly(2027, 2, 1), "GA", 80_000m);
        var service = CreateService(db);
        var quote = await SeedQuoteAsync(db, program, carrier, "GA", 10_000m);

        var noLimit = await service.EnsureBindCapacityAsync(quote.Id, new DateOnly(2027, 6, 1), Array.Empty<string>(), Guid.NewGuid());
        await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));
        var warning = await service.EnsureBindCapacityAsync(quote.Id, new DateOnly(2027, 6, 1), Array.Empty<string>(), Guid.NewGuid());

        Assert.True(noLimit.IsSuccess);
        Assert.True(warning.IsSuccess);
        Assert.Empty(db.AuthorityApprovalRequests);
    }

    [Fact]
    public async Task Create_RejectsOverlappingPeriodAndBadThresholds()
    {
        await using var db = CreateDb();
        var (_, _, lob) = await SeedSetupAsync(db);
        var service = CreateService(db);
        await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));

        var overlap = await service.CreateAsync(Request(lob.Id, premiumLimit: 50_000m) with { PeriodStart = new DateOnly(2027, 6, 1), PeriodEnd = new DateOnly(2028, 5, 31) });
        var thresholds = await service.CreateAsync(Request(lob.Id, premiumLimit: 50_000m, stateCode: "GA") with { WarnAtPercent = 101m, BlockAtPercent = 100m });
        var zero = await service.CreateAsync(Request(lob.Id, premiumLimit: 0m, stateCode: "GA"));
        var nextYear = await service.CreateAsync(Request(lob.Id, premiumLimit: 50_000m) with { PeriodStart = new DateOnly(2028, 1, 1), PeriodEnd = new DateOnly(2028, 12, 31) });

        Assert.Equal("BINDER_CAPACITY_LIMIT_OVERLAP", overlap.ErrorCode);
        Assert.Equal("INVALID_THRESHOLD", thresholds.ErrorCode);
        Assert.Equal("INVALID_PREMIUM_LIMIT", zero.ErrorCode);
        Assert.True(nextYear.IsSuccess, nextYear.ErrorMessage);
    }

    [Fact]
    public async Task Delete_SoftDeletesAndDropsFromUtilization()
    {
        await using var db = CreateDb();
        var (_, _, lob) = await SeedSetupAsync(db);
        var service = CreateService(db);
        var created = await service.CreateAsync(Request(lob.Id, premiumLimit: 100_000m));

        var deleted = await service.DeleteAsync(created.Value!.Id);

        Assert.True(deleted.IsSuccess);
        Assert.Empty(await service.GetUtilizationAsync(includeInactive: true));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static BinderCapacityService CreateService(ApplicationDbContext db)
        => new(db, new AuthorityApprovalService(db));

    private static UpsertBinderCapacityLimitRequest Request(Guid lobId, decimal premiumLimit, string? stateCode = null)
        => new(lobId, stateCode, "TEST-BINDER", PeriodStart, PeriodEnd, premiumLimit,
            BinderCapacityPremiumBasis.Gross, 85m, 100m, true, null);

    private static async Task<(ProgramConfiguration Program, Carrier Carrier, ProgramCarrierLineOfBusiness Lob)> SeedSetupAsync(ApplicationDbContext db)
    {
        var program = new ProgramConfiguration { Name = "Longleaf", Code = "LONGLEAF", IsActive = true };
        var carrier = new Carrier { Name = "Test Carrier", IsActive = true };
        var programCarrier = new ProgramCarrier
        {
            ProgramConfiguration = program,
            Carrier = carrier,
            IsActive = true,
            EffectiveDate = new DateOnly(2025, 1, 1),
        };
        var lob = new ProgramCarrierLineOfBusiness
        {
            ProgramCarrier = programCarrier,
            LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
            IsActive = true,
            EffectiveDate = new DateOnly(2025, 1, 1),
        };
        db.AddRange(program, carrier, programCarrier, lob);
        await db.SaveChangesAsync();
        return (program, carrier, lob);
    }

    private static Submission NewSubmission(string state) => new()
    {
        SubmissionNumber = $"SUB-{Guid.NewGuid():N}",
        Insured = new Insured
        {
            InsuredType = InsuredType.Commercial,
            CompanyName = "Test Logging LLC",
            AddressLine1 = "100 Main",
            City = "Macon",
            State = state,
            ZipCode = "31201",
            CreatedById = Guid.NewGuid(),
        },
        UnderwriterId = Guid.NewGuid(),
        CreatedById = Guid.NewGuid(),
    };

    private static async Task<Quote> SeedQuoteAsync(ApplicationDbContext db, ProgramConfiguration program, Carrier carrier, string state, decimal premium)
    {
        var quote = new Quote
        {
            QuoteNumber = $"Q-{Guid.NewGuid():N}",
            Submission = NewSubmission(state),
            ProgramId = program.Id,
            CarrierId = carrier.Id,
            LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
            Status = QuoteStatus.Quoted,
            EffectiveDate = new DateOnly(2027, 6, 1),
            ExpirationDate = new DateOnly(2028, 6, 1),
            PremiumAmount = premium,
            TotalPremium = premium,
            CarrierCommissionRate = 0.25m,
            CreatedById = Guid.NewGuid(),
        };
        db.Add(quote);
        await db.SaveChangesAsync();
        return quote;
    }

    private static async Task<Policy> SeedInvoiceAsync(
        ApplicationDbContext db,
        ProgramConfiguration program,
        Carrier carrier,
        DateOnly effectiveDate,
        string state,
        decimal grossPremium,
        string status = "Posted",
        decimal commission = 0m,
        Policy? policy = null)
    {
        if (policy is null)
        {
            var submission = NewSubmission(state);
            var quote = new Quote
            {
                QuoteNumber = $"Q-{Guid.NewGuid():N}",
                Submission = submission,
                ProgramId = program.Id,
                CarrierId = carrier.Id,
                LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                Status = QuoteStatus.Bound,
                EffectiveDate = effectiveDate,
                ExpirationDate = effectiveDate.AddYears(1),
                PremiumAmount = grossPremium,
                TotalPremium = grossPremium,
                CreatedById = Guid.NewGuid(),
            };
            policy = new Policy
            {
                PolicyNumber = $"LLY-GL-{Guid.NewGuid():N}",
                Submission = submission,
                BoundQuote = quote,
                ProgramId = program.Id,
                CarrierId = carrier.Id,
                LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                EffectiveDate = effectiveDate,
                ExpirationDate = effectiveDate.AddYears(1),
                PremiumAmount = grossPremium,
                TotalPremium = grossPremium,
                BoundDate = effectiveDate,
            };
        }

        var transaction = new PolicyTransaction
        {
            Policy = policy,
            TransactionType = grossPremium < 0 ? TransactionType.Cancellation : TransactionType.NewBusiness,
            Status = PolicyTransactionStatus.Completed,
            TransactionNumber = $"TXN-{Guid.NewGuid():N}",
            EffectiveDate = effectiveDate,
            ExpirationDate = effectiveDate.AddYears(1),
            PremiumChange = grossPremium,
            NewTotalPremium = grossPremium,
        };
        var invoice = new Invoice
        {
            InvoiceNumber = $"INV-{Guid.NewGuid():N}",
            PolicyTransactionId = transaction.Id,
            EffectiveDate = effectiveDate,
            InvoiceDate = effectiveDate,
            GrossPremium = grossPremium,
            CommissionAmount = commission,
            TotalAmount = grossPremium,
            Status = status,
            LedgerTransactionId = Guid.NewGuid(),
            CreatedBy = Guid.NewGuid(),
        };
        db.AddRange(transaction, invoice);
        await db.SaveChangesAsync();
        return policy;
    }

    private static ApplicationDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ApplicationDbContext(options);
    }
}
