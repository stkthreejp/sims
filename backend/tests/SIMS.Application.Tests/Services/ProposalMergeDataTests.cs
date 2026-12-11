using SIMS.Application.Common;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Services;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class ProposalMergeDataTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static Quote BuildGlQuote()
    {
        var insured = new Insured
        {
            InsuredType = InsuredType.Commercial,
            CompanyName = "Pine & Sons Logging",
            Dba = "Pine Country",
            AddressLine1 = "1 Timber Rd",
            City = "Forsyth",
            State = "GA",
            ZipCode = "31029",
        };
        var submission = new Submission
        {
            SubmissionNumber = "SUB-9",
            Insured = insured,
            Underwriter = new User { FirstName = "Uma", LastName = "Writer", Email = "uma@example.com" },
            GLCoverages = new SubmissionGLCoverages
            {
                EachOccurrence = 1_000_000m,
                GeneralAggregate = 2_000_000m,
                LoggingLumberingLimit = 100_000m,
            },
        };
        submission.Locations.Add(new SubmissionLocation { LocationNumber = 1, Address = "1 Timber Rd", City = "Forsyth", State = "GA" });
        submission.Locations.Add(new SubmissionLocation { LocationNumber = 2, Address = "9 Mill St", City = "Aiken", State = "SC" });
        submission.GLClassifications.Add(new SubmissionGLClassification
        {
            LocationNumber = 1, ClassCode = "97111", Description = "Logging", PremiumBasis = "Payroll", Exposure = 135_000m,
        });

        var quote = new Quote
        {
            QuoteNumber = "Q-77",
            LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
            EffectiveDate = new DateOnly(2027, 1, 1),
            ExpirationDate = new DateOnly(2028, 1, 1),
            PremiumAmount = 5_500m,
            Carrier = new Carrier { Name = "Lloyd's", AmBestRating = "A XV" },
            Submission = submission,
            UWWriteup = new QuoteUWWriteup(),
        };
        quote.UWWriteup.Conditions.Add(new QuoteUWWriteupCondition { Text = "Signed application", SortOrder = 2 });
        quote.UWWriteup.Conditions.Add(new QuoteUWWriteupCondition { Text = "Five years of loss runs", SortOrder = 1 });
        quote.UWWriteup.Conditions.Add(new QuoteUWWriteupCondition { Text = "Removed", SortOrder = 0, IsDeleted = true });
        return quote;
    }

    private static QuoteRatingSnapshot BuildSnapshot()
    {
        var snapshot = new QuoteRatingSnapshot { ScheduleModifier = 1.0m, GrandTotalPremium = 5_500m };
        snapshot.Lines.Add(new QuoteRatingLine
        {
            ExposureRef = "GL-001-97111",
            Inputs = "{\"class_code\":\"97111\",\"base_po\":4000,\"base_pco\":500}",
            FactorsApplied = "{\"co_rate_334\":29.63,\"ilf_po\":1.1,\"ilf_pco\":1.2}",
            LinePremium = 5_000m,
        });
        snapshot.Lines.Add(new QuoteRatingLine { ExposureRef = "GL-END-LL", Inputs = "{\"type\":\"Logging & Lumbering Endorsement\"}", LinePremium = 250m });
        snapshot.Lines.Add(new QuoteRatingLine { ExposureRef = "ADDINT-AI", Inputs = "{\"type\":\"Additional Insured\",\"blanket\":true,\"count\":1}", LinePremium = 250m });
        return snapshot;
    }

    [Fact]
    public void Build_SplitsPremiumIntoBaseEndorsementsAndFees()
    {
        var fees = new List<InvoiceLine>
        {
            new() { FeeDisplayName = "Policy Fee", FeeCategory = "PolicyFee", Amount = 250m },
            new() { FeeDisplayName = "GA Surplus Lines Tax", FeeCategory = "Tax", Amount = 220m },
        };

        var data = ProposalMergeData.Build(BuildGlQuote(), BuildSnapshot(), fees, [], null, Today);

        Assert.Equal(5_000m, data.Values["Proposal.BasePremium"]);
        Assert.Equal(500m, data.Values["Proposal.EndorsementPremium"]);
        Assert.Equal(470m, data.Values["Proposal.FeesTotal"]);
        Assert.Equal(5_970m, data.Values["Proposal.TotalCost"]);
        Assert.Equal(Today.AddDays(30), data.Values["Proposal.ValidUntil"]);
        Assert.Equal(2, data.RepeatingValues["Fees"].Count);
    }

    [Fact]
    public void Build_AddsClassificationSplitAndLocation()
    {
        var data = ProposalMergeData.Build(BuildGlQuote(), BuildSnapshot(), [], [], null, Today);

        var row = Assert.Single(data.RepeatingValues["GLClassifications"]);
        Assert.Equal("1 Timber Rd, Forsyth, GA", row["Location"]);
        Assert.Equal(37.038m, row["Rate"]); // net: 5,000 ÷ (4,000 ÷ 29.63) units
        Assert.Equal(4_400m, row["PremOpsPremium"]);
        Assert.Equal(600m, row["ProductsPremium"]);
        Assert.Equal(4_400m, data.Values["GL.PremOpsTotal"]);
        Assert.Equal(600m, data.Values["GL.ProductsTotal"]);
        Assert.Equal("GA · SC", data.Values["Locations.States"]);
        Assert.Equal(2, data.Values["Locations.Count"]);
    }

    [Fact]
    public void Build_FoldsScheduleModifierIntoNetClassFigures()
    {
        var snapshot = BuildSnapshot();
        snapshot.ScheduleModifier = 0.85m;

        var data = ProposalMergeData.Build(BuildGlQuote(), snapshot, [], [], null, Today);

        var row = Assert.Single(data.RepeatingValues["GLClassifications"]);
        Assert.Equal(31.482m, row["Rate"]);
        Assert.Equal(3_740m, row["PremOpsPremium"]);
        Assert.Equal(510m, row["ProductsPremium"]);
        Assert.Equal(4_250m, row["Premium"]);
        Assert.Equal(3_740m, data.Values["GL.PremOpsTotal"]);
        Assert.Equal(510m, data.Values["GL.ProductsTotal"]);
    }

    [Fact]
    public void Build_PutsRoundingDifferenceOnLargestClassRow()
    {
        var quote = BuildGlQuote();
        quote.PremiumAmount = 5_501m; // base premium 5,001 vs class rows 5,000

        var data = ProposalMergeData.Build(quote, BuildSnapshot(), [], [], null, Today);

        var row = Assert.Single(data.RepeatingValues["GLClassifications"]);
        Assert.Equal(4_401m, row["PremOpsPremium"]);
        Assert.Equal(5_001m, row["Premium"]);
        Assert.Equal(4_401m, data.Values["GL.PremOpsTotal"]);
        Assert.Equal(5_001m, data.Values["Proposal.BasePremium"]);
    }

    [Fact]
    public void Build_ListsEndorsementDetailAndOrderedConditions()
    {
        var data = ProposalMergeData.Build(BuildGlQuote(), BuildSnapshot(), [], [], null, Today);

        var endorsements = data.RepeatingValues["OptionalEndorsements"];
        Assert.Contains(endorsements, r => (string?)r["EndorsementName"] == "Blanket Additional Insured"
            && (string?)r["EndorsementDetail"] == "Blanket, where required by written contract");
        Assert.Contains(endorsements, r => (string?)r["EndorsementDetail"] == "$100,000");

        var conditions = data.RepeatingValues["QuoteConditions"];
        Assert.Equal(["Five years of loss runs", "Signed application"], conditions.Select(c => (string?)c["ConditionText"]));
    }

    [Fact]
    public void Build_TemplateMergeEncodesValuesAndNumbersRows()
    {
        var data = ProposalMergeData.Build(BuildGlQuote(), BuildSnapshot(), [], [], null, Today);
        const string template = "<h1>{{Insured.Name}}</h1><i>{{Insured.DbaLine}}</i><b>{{GL.EachOccurrence|currency0}}</b>"
            + "<ul>{{#QuoteConditions}}<li>{{RowNumber2}} {{ConditionText}}</li>{{/QuoteConditions}}</ul>"
            + "<p>{{Proposal.Date|MMMM d, yyyy}}</p>";

        var html = new DocumentMergeService().MergeText(template, data);

        Assert.Contains("<h1>Pine &amp; Sons Logging</h1>", html);
        Assert.Contains("<i>dba Pine Country</i>", html);
        Assert.Contains("<b>$1,000,000</b>", html);
        Assert.Contains("<li>01 Five years of loss runs</li><li>02 Signed application</li>", html);
        Assert.Contains("<p>December 10, 2026</p>", html);
    }
}
