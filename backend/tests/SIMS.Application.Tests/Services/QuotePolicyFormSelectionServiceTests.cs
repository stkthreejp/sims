using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class QuotePolicyFormSelectionServiceTests
{
    [Fact]
    public async Task ResetFromPackageAsync_PrefersProgramPackageOverGenericPackage()
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "NC", PolicyLineOfBusiness.InlandMarine, programId);
        var genericForm = CreateTemplate("GEN-NC", "Generic NC notice");
        var programForm = CreateTemplate("LONG-NC", "Longleaf NC notice");
        var genericPackage = CreatePackage(carrier, PolicyLineOfBusiness.InlandMarine, "NC", "Generic NC package", null, genericForm);
        var programPackage = CreatePackage(carrier, PolicyLineOfBusiness.InlandMarine, "NC", "Longleaf NC package", programId, programForm);
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, genericForm, programForm, genericPackage, programPackage);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var selection = Assert.Single(result.Value!);
        Assert.Equal(programForm.Id, selection.PolicyFormTemplateId);
        Assert.Equal("LONG-NC", selection.FormNumber);
    }

    [Fact]
    public async Task ResetFromPackageAsync_FallsBackToGenericPackageWhenProgramPackageIsMissing()
    {
        await using var db = CreateDb();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "SC", PolicyLineOfBusiness.GeneralLiability, Guid.NewGuid());
        var genericForm = CreateTemplate("GEN-SC", "Generic SC notice");
        var genericPackage = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "SC", "Generic SC package", null, genericForm);
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, genericForm, genericPackage);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var selection = Assert.Single(result.Value!);
        Assert.Equal(genericForm.Id, selection.PolicyFormTemplateId);
        Assert.Equal("GEN-SC", selection.FormNumber);
    }

    [Fact]
    public async Task ResetFromPackageAsync_UsesProgramAllStatePackageWhenStateOverrideIsMissing()
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "GA", PolicyLineOfBusiness.InlandMarine, programId);
        var genericStateForm = CreateTemplate("GEN-GA", "Generic GA notice");
        var programAllStateForm = CreateTemplate("LONG-IM", "Longleaf IM packet");
        var genericStatePackage = CreatePackage(carrier, PolicyLineOfBusiness.InlandMarine, "GA", "Generic GA package", null, genericStateForm);
        var programAllStatePackage = CreatePackage(carrier, PolicyLineOfBusiness.InlandMarine, null, "Longleaf IM package", programId, programAllStateForm);
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, genericStateForm, programAllStateForm, genericStatePackage, programAllStatePackage);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var selection = Assert.Single(result.Value!);
        Assert.Equal(programAllStateForm.Id, selection.PolicyFormTemplateId);
        Assert.Equal("LONG-IM", selection.FormNumber);
    }

    [Fact]
    public async Task ResetFromPackageAsync_PrefersProgramStatePackageOverProgramAllStatePackage()
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "AL", PolicyLineOfBusiness.GeneralLiability, programId);
        var allStateForm = CreateTemplate("LONG-GL", "Longleaf GL packet");
        var stateForm = CreateTemplate("LONG-AL", "Longleaf AL notice");
        var allStatePackage = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, null, "Longleaf GL package", programId, allStateForm);
        var statePackage = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "AL", "Longleaf AL package", programId, stateForm);
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, allStateForm, stateForm, allStatePackage, statePackage);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var selection = Assert.Single(result.Value!);
        Assert.Equal(stateForm.Id, selection.PolicyFormTemplateId);
        Assert.Equal("LONG-AL", selection.FormNumber);
    }

    [Theory]
    [InlineData(5, 1, false)]
    [InlineData(6, 0, true)]
    [InlineData(6, 1, false)]
    public async Task ResetFromPackageAsync_GLClassificationCountTriggerCountsActiveClasses(int classCount, int deletedCount, bool expectSchedule)
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "GA", PolicyLineOfBusiness.GeneralLiability, programId);
        var decForm = CreateTemplate("CG DS 01 10 01", "GL declarations");
        var scheduleForm = CreateTemplate("CLASS-SCHED", "Schedule of classifications");
        var package = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "GA", "DALE GL GA", programId, decForm);
        package.Forms.Add(new PolicyPackageForm
        {
            Id = Guid.NewGuid(),
            PolicyPackageConfigurationId = package.Id,
            PolicyPackageConfiguration = package,
            PolicyFormTemplateId = scheduleForm.Id,
            PolicyFormTemplate = scheduleForm,
            SequenceOrder = 2,
            FormType = PolicyFormType.Conditional,
            TriggerConditionJson = "{\"path\":\"Submission.GLClassificationCount\",\"greaterThan\":5}",
        });
        for (var i = 0; i < classCount; i++)
        {
            quote.Submission.GLClassifications.Add(new SubmissionGLClassification
            {
                Id = Guid.NewGuid(),
                SubmissionId = quote.Submission.Id,
                LocationNumber = 1,
                ClassCode = $"{10000 + i}",
                IsDeleted = i < deletedCount,
            });
        }
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, decForm, scheduleForm, package);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Value!, s => s.FormNumber == "CG DS 01 10 01");
        Assert.Equal(expectSchedule, result.Value!.Any(s => s.FormNumber == "CLASS-SCHED"));
    }

    [Theory]
    [InlineData(true, "LMA5389")]
    [InlineData(false, "LMA5390")]
    public async Task ResetFromPackageAsync_GLIncludeTriaPicksMatchingTerrorismForm(bool includeTria, string expectedForm)
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "GA", PolicyLineOfBusiness.GeneralLiability, programId);
        quote.Submission.GLCoverages = new SubmissionGLCoverages
        {
            Id = Guid.NewGuid(),
            SubmissionId = quote.Submission.Id,
            IncludeTria = includeTria,
        };
        var decForm = CreateTemplate("CG DS 01 10 01", "GL declarations");
        var boughtForm = CreateTemplate("LMA5389", "TRIA purchased");
        var notBoughtForm = CreateTemplate("LMA5390", "TRIA not purchased");
        var package = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "GA", "DALE GL GA", programId, decForm);
        var order = 2;
        foreach (var (form, equals) in new[] { (boughtForm, "true"), (notBoughtForm, "false") })
        {
            package.Forms.Add(new PolicyPackageForm
            {
                Id = Guid.NewGuid(),
                PolicyPackageConfigurationId = package.Id,
                PolicyPackageConfiguration = package,
                PolicyFormTemplateId = form.Id,
                PolicyFormTemplate = form,
                SequenceOrder = order++,
                FormType = PolicyFormType.Conditional,
                TriggerConditionJson = "{\"path\":\"Submission.GLIncludeTria\",\"equals\":" + equals + "}",
            });
        }
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, decForm, boughtForm, notBoughtForm, package);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var terrorismForms = result.Value!.Where(s => s.FormNumber.StartsWith("LMA53")).Select(s => s.FormNumber).ToList();
        Assert.Equal(new[] { expectedForm }, terrorismForms);
    }

    public enum InterestSetup { None, BlanketRow, BlanketGlFlag, NamedRecord, GlCountOnly }

    [Theory]
    [InlineData(InterestSetup.None, new string[0])]
    [InlineData(InterestSetup.BlanketRow, new[] { "SMMLL CG 20 600 01 22", "SMMLL CG 20 96 01 22" })]
    [InlineData(InterestSetup.BlanketGlFlag, new[] { "SMMLL CG 20 600 01 22", "SMMLL CG 20 96 01 22" })]
    [InlineData(InterestSetup.NamedRecord, new[] { "CG 20 10 12 19", "CG 24 04 12 19" })]
    [InlineData(InterestSetup.GlCountOnly, new[] { "CG 20 10 12 19", "CG 24 04 12 19" })]
    public async Task ResetFromPackageAsync_AttachesBlanketOrScheduledAiWosForms(InterestSetup setup, string[] expectedForms)
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "GA", PolicyLineOfBusiness.GeneralLiability, programId);
        var gl = new SubmissionGLCoverages { Id = Guid.NewGuid(), SubmissionId = quote.Submission.Id };
        quote.Submission.GLCoverages = gl;
        switch (setup)
        {
            case InterestSetup.BlanketRow:
                quote.Submission.AdditionalInterestBlankets.Add(new SubmissionAdditionalInterestBlanket
                {
                    Id = Guid.NewGuid(),
                    SubmissionId = quote.Submission.Id,
                    LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                    AdditionalInsured = true,
                    WaiverOfSubrogation = true,
                });
                break;
            case InterestSetup.BlanketGlFlag:
                gl.AiBlanket = true;
                gl.WosBlanket = true;
                break;
            case InterestSetup.NamedRecord:
                quote.Submission.AdditionalInterests.Add(new SubmissionAdditionalInterest
                {
                    Id = Guid.NewGuid(),
                    SubmissionId = quote.Submission.Id,
                    LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
                    Name = "Mill Co",
                    AdditionalInsured = true,
                    WaiverOfSubrogation = true,
                });
                break;
            case InterestSetup.GlCountOnly:
                gl.AiIndividualCount = 2;
                gl.WosIndividualCount = 1;
                break;
        }

        var decForm = CreateTemplate("CG DS 01 10 01", "GL declarations");
        var package = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "GA", "DALE GL GA", programId, decForm);
        var conditional = new[]
        {
            (CreateTemplate("SMMLL CG 20 600 01 22", "Blanket AI"), "{\"path\":\"Submission.BlanketAdditionalInsured\",\"equals\":true}"),
            (CreateTemplate("CG 20 10 12 19", "Scheduled AI"), "{\"path\":\"Submission.ScheduledAdditionalInsuredCount\",\"greaterThan\":0}"),
            (CreateTemplate("SMMLL CG 20 96 01 22", "Blanket WOS"), "{\"path\":\"Submission.BlanketWaiverOfSubrogation\",\"equals\":true}"),
            (CreateTemplate("CG 24 04 12 19", "Scheduled WOS"), "{\"path\":\"Submission.ScheduledWaiverOfSubrogationCount\",\"greaterThan\":0}"),
        };
        var order = 2;
        foreach (var (form, trigger) in conditional)
        {
            package.Forms.Add(new PolicyPackageForm
            {
                Id = Guid.NewGuid(),
                PolicyPackageConfigurationId = package.Id,
                PolicyPackageConfiguration = package,
                PolicyFormTemplateId = form.Id,
                PolicyFormTemplate = form,
                SequenceOrder = order++,
                FormType = PolicyFormType.Conditional,
                TriggerConditionJson = trigger,
            });
            db.Add(form);
        }
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, quote, decForm, package);
        await db.SaveChangesAsync();

        var result = await CreateService(db).ResetFromPackageAsync(quote.Id);

        Assert.True(result.IsSuccess);
        var attached = result.Value!.Select(s => s.FormNumber).Where(n => n != "CG DS 01 10 01").OrderBy(n => n).ToArray();
        Assert.Equal(expectedForms.OrderBy(n => n).ToArray(), attached);
    }

    [Fact]
    public async Task GetOrSeedAsync_AddsConditionalFormsTriggeredAfterSeedingAndDropsOnesNoLongerTriggered()
    {
        await using var db = CreateDb();
        var programId = Guid.NewGuid();
        var carrier = new Carrier { Id = Guid.NewGuid(), Name = "Oden Specialty" };
        var quote = CreateQuote(carrier, "GA", PolicyLineOfBusiness.GeneralLiability, programId);
        var gl = new SubmissionGLCoverages { Id = Guid.NewGuid(), SubmissionId = quote.Submission.Id, Submission = quote.Submission };
        quote.Submission.GLCoverages = gl;

        var decForm = CreateTemplate("CG DS 01 10 01", "GL declarations");
        var scheduledAi = CreateTemplate("CG 20 10 12 19", "Scheduled AI");
        var loggingForm = CreateTemplate("SMMLL CG 21 24 01 22", "Logging and lumbering");
        var namedSchedule = CreateTemplate("NI SCHED 08 12", "Schedule of named insureds");
        var package = CreatePackage(carrier, PolicyLineOfBusiness.GeneralLiability, "GA", "DALE GL GA", programId, decForm);
        var order = 2;
        foreach (var (form, trigger) in new[]
                 {
                     (scheduledAi, "{\"path\":\"Submission.ScheduledAdditionalInsuredCount\",\"greaterThan\":0}"),
                     (loggingForm, "{\"path\":\"Submission.GLLoggingLumberingLimit\",\"greaterThan\":0}"),
                     (namedSchedule, "{\"path\":\"Submission.NamedInsuredCount\",\"greaterThan\":0}"),
                 })
        {
            package.Forms.Add(new PolicyPackageForm
            {
                Id = Guid.NewGuid(),
                PolicyPackageConfigurationId = package.Id,
                PolicyPackageConfiguration = package,
                PolicyFormTemplateId = form.Id,
                PolicyFormTemplate = form,
                SequenceOrder = order++,
                FormType = PolicyFormType.Conditional,
                TriggerConditionJson = trigger,
            });
            db.Add(form);
        }
        db.AddRange(carrier, quote.Submission.Insured, quote.Submission, gl, quote, decForm, package);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        // Forms tab opened before any AI, L&L or named insured was entered.
        var seeded = await service.GetOrSeedAsync(quote.Id);
        Assert.Equal(new[] { "CG DS 01 10 01" }, seeded.Value!.Select(s => s.FormNumber).ToArray());

        gl.AiIndividualCount = 3;
        gl.LoggingLumberingLimit = 1_000_000m;
        db.Add(new SubmissionAdditionalInterest
        {
            Id = Guid.NewGuid(),
            SubmissionId = quote.Submission.Id,
            LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
            Name = "Second Named Insured LLC",
            NamedInsured = true,
        });
        await db.SaveChangesAsync();

        var synced = await service.GetOrSeedAsync(quote.Id);
        Assert.Equal(
            new[] { "CG DS 01 10 01", "CG 20 10 12 19", "SMMLL CG 21 24 01 22", "NI SCHED 08 12" },
            synced.Value!.Select(s => s.FormNumber).ToArray());

        gl.LoggingLumberingLimit = null;
        await db.SaveChangesAsync();
        var dropped = await service.GetOrSeedAsync(quote.Id);
        Assert.DoesNotContain(dropped.Value!, s => s.FormNumber == "SMMLL CG 21 24 01 22");

        quote.Status = QuoteStatus.Bound;
        gl.LoggingLumberingLimit = 1_000_000m;
        await db.SaveChangesAsync();
        var bound = await service.GetOrSeedAsync(quote.Id);
        Assert.DoesNotContain(bound.Value!, s => s.FormNumber == "SMMLL CG 21 24 01 22");
    }

    private static QuotePolicyFormSelectionService CreateService(PolicyFormsTestDbContext db)
    {
        var provider = new ServiceCollection()
            .AddSingleton<DbContext>(db)
            .BuildServiceProvider();

        return new QuotePolicyFormSelectionService(provider);
    }

    private static PolicyFormsTestDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<PolicyFormsTestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new PolicyFormsTestDbContext(options);
    }

    private static Quote CreateQuote(Carrier carrier, string state, PolicyLineOfBusiness lob, Guid? programId)
    {
        var insured = new Insured
        {
            Id = Guid.NewGuid(),
            InsuredType = InsuredType.Commercial,
            CompanyName = "Test Insured",
            State = state,
        };
        var submission = new Submission
        {
            Id = Guid.NewGuid(),
            SubmissionNumber = "SUB-1",
            InsuredId = insured.Id,
            Insured = insured,
        };

        return new Quote
        {
            Id = Guid.NewGuid(),
            QuoteNumber = "Q-1",
            CarrierId = carrier.Id,
            Carrier = carrier,
            SubmissionId = submission.Id,
            Submission = submission,
            ProgramId = programId,
            LineOfBusiness = lob,
            EffectiveDate = new DateOnly(2026, 6, 1),
            ExpirationDate = new DateOnly(2027, 6, 1),
        };
    }

    private static PolicyFormTemplate CreateTemplate(string formNumber, string name) => new()
    {
        Id = Guid.NewGuid(),
        FormNumber = formNumber,
        Name = name,
        DocumentType = DocumentType.PolicyForm,
        IsActive = true,
    };

    private static PolicyPackageConfiguration CreatePackage(
        Carrier carrier,
        PolicyLineOfBusiness lob,
        string? state,
        string name,
        Guid? programId,
        PolicyFormTemplate form)
    {
        var package = new PolicyPackageConfiguration
        {
            Id = Guid.NewGuid(),
            CarrierId = carrier.Id,
            Carrier = carrier,
            ProgramConfigurationId = programId,
            LineOfBusiness = lob,
            State = state,
            Name = name,
            IsActive = true,
        };
        package.Forms.Add(new PolicyPackageForm
        {
            Id = Guid.NewGuid(),
            PolicyPackageConfigurationId = package.Id,
            PolicyPackageConfiguration = package,
            PolicyFormTemplateId = form.Id,
            PolicyFormTemplate = form,
            SequenceOrder = 1,
            FormType = PolicyFormType.Mandatory,
        });
        return package;
    }

    private sealed class PolicyFormsTestDbContext : DbContext
    {
        public PolicyFormsTestDbContext(DbContextOptions<PolicyFormsTestDbContext> options) : base(options)
        {
        }

        public DbSet<Carrier> Carriers => Set<Carrier>();
        public DbSet<Insured> Insureds => Set<Insured>();
        public DbSet<Submission> Submissions => Set<Submission>();
        public DbSet<Quote> Quotes => Set<Quote>();
        public DbSet<PolicyFormTemplate> PolicyFormTemplates => Set<PolicyFormTemplate>();
        public DbSet<PolicyPackageConfiguration> PolicyPackageConfigurations => Set<PolicyPackageConfiguration>();
        public DbSet<PolicyPackageForm> PolicyPackageForms => Set<PolicyPackageForm>();
        public DbSet<QuotePolicyFormSelection> QuotePolicyFormSelections => Set<QuotePolicyFormSelection>();
        public DbSet<SubmissionAdditionalInterest> SubmissionAdditionalInterests => Set<SubmissionAdditionalInterest>();
        public DbSet<SubmissionAdditionalInterestBlanket> SubmissionAdditionalInterestBlankets => Set<SubmissionAdditionalInterestBlanket>();
        public DbSet<SubmissionLocation> SubmissionLocations => Set<SubmissionLocation>();
        public DbSet<QuoteRatingSnapshot> QuoteRatingSnapshots => Set<QuoteRatingSnapshot>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Carrier>().Ignore(c => c.LinesOfBusiness);
            modelBuilder.Entity<Carrier>().Ignore(c => c.Contacts);
            modelBuilder.Entity<Carrier>().Ignore(c => c.Quotes);
            modelBuilder.Entity<Insured>().Ignore(i => i.CreatedBy);
            modelBuilder.Entity<Insured>().Ignore(i => i.Submissions);
            modelBuilder.Entity<Submission>().Ignore(s => s.Agent);
            modelBuilder.Entity<Submission>().Ignore(s => s.Underwriter);
            modelBuilder.Entity<Submission>().Ignore(s => s.AssistantUW);
            modelBuilder.Entity<Submission>().Ignore(s => s.CreatedBy);
            modelBuilder.Entity<Submission>().Ignore(s => s.Quotes);
            modelBuilder.Entity<Submission>().Ignore(s => s.Drivers);
            modelBuilder.Entity<Submission>().Ignore(s => s.Vehicles);
            modelBuilder.Entity<Submission>().Ignore(s => s.PriorCarriers);
            modelBuilder.Entity<Submission>().Ignore(s => s.LossYears);
            modelBuilder.Entity<Submission>().Ignore(s => s.Equipment);
            modelBuilder.Entity<Submission>().Ignore(s => s.Supplemental);
            modelBuilder.Entity<Submission>().Ignore(s => s.IMCoverages);
            modelBuilder.Entity<Submission>().Ignore(s => s.RenewingPolicy);
            modelBuilder.Entity<Quote>().Ignore(q => q.CreatedBy);
            modelBuilder.Entity<Quote>().Ignore(q => q.Notes);
            modelBuilder.Entity<Quote>().Ignore(q => q.Attachments);
            modelBuilder.Entity<Quote>().Ignore(q => q.UWWriteup);
            modelBuilder.Entity<Quote>().Ignore(q => q.Program);
            modelBuilder.Entity<PolicyFormTemplate>().Ignore(f => f.FieldMappings);
            modelBuilder.Entity<PolicyPackageConfiguration>().Ignore(p => p.ProgramConfiguration);
            modelBuilder.Entity<PolicyPackageConfiguration>().HasMany(p => p.Forms).WithOne(f => f.PolicyPackageConfiguration);
            modelBuilder.Entity<PolicyPackageForm>().HasOne(f => f.PolicyFormTemplate).WithMany();
            modelBuilder.Entity<QuoteRatingSnapshot>().Ignore(s => s.Quote);
            modelBuilder.Entity<QuoteRatingSnapshot>().Ignore(s => s.PolicyTransaction);
            modelBuilder.Entity<QuoteRatingSnapshot>().Ignore(s => s.RatingPlanVersion);
            modelBuilder.Entity<QuoteRatingSnapshot>().Ignore(s => s.RatedBy);
            modelBuilder.Entity<QuoteRatingSnapshot>().Ignore(s => s.Lines);
        }
    }
}
