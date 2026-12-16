using SIMS.Application.Common;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Services;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class GeneralLiabilityMergeDataTests
{
    private static Submission BuildSubmission()
    {
        var submission = new Submission
        {
            Insured = new Insured { EntityType = BusinessEntityType.LLC },
            DescriptionOfOperations = "Logging and Lumbering",
            RenewingPolicy = new Policy { PolicyNumber = "LLGL-000007-00" },
            GLCoverages = new SubmissionGLCoverages
            {
                EachOccurrence = 1_000_000m,
                GeneralAggregate = 2_000_000m,
                ProductsCompletedOps = 2_000_000m,
                PersonalAndAdvInjury = 1_000_000m,
                DamageToRentedPremises = 50_000m,
                MedicalExpense = 5_000m,
                LoggingLumberingLimit = 100_000m,
                AiBlanket = true,
                WosBlanket = true,
                PrimaryNonContributory = false,
                IncludeTria = false,
            },
        };
        submission.GLClassifications.Add(new SubmissionGLClassification
        {
            LocationNumber = 1, ClassCode = "97111", Description = "Logging and Lumbering",
            PremiumBasis = "Payroll", Exposure = 135_000m,
        });
        submission.GLClassifications.Add(new SubmissionGLClassification
        {
            LocationNumber = 1, ClassCode = "91581", Description = "Deleted row", IsDeleted = true,
        });
        submission.Locations.Add(new SubmissionLocation
        {
            LocationNumber = 1, Address = "690 Bunn Road", City = "Forsyth", State = "GA", ZipCode = "31029",
        });
        return submission;
    }

    private static QuoteRatingSnapshot BuildSnapshot()
    {
        var snapshot = new QuoteRatingSnapshot();
        snapshot.Lines.Add(new QuoteRatingLine { ExposureRef = "GL-001-97111", LinePremium = 4215.41m });
        snapshot.Lines.Add(new QuoteRatingLine
        {
            ExposureRef = "GL-END-LL", Inputs = "{\"type\":\"Logging & Lumbering Endorsement\"}", LinePremium = 250m,
        });
        snapshot.Lines.Add(new QuoteRatingLine
        {
            ExposureRef = "ADDINT-AI", Inputs = "{\"type\":\"Additional Insured\",\"blanket\":true}", LinePremium = 250m,
        });
        return snapshot;
    }

    [Fact]
    public void Apply_ExposesLimitsAndAccountFields()
    {
        var data = new DocumentMergeData();

        GeneralLiabilityMergeData.Apply(data, BuildSubmission(), BuildSnapshot(), [], "B1098P250523");

        Assert.Equal(1_000_000m, data.Values["GL.EachOccurrence"]);
        Assert.Equal(50_000m, data.Values["GL.DamageToRentedPremises"]);
        Assert.Equal(100_000m, data.Values["GL.LoggingLumberingLimit"]);
        Assert.Equal("Yes", data.Values["GL.AdditionalInsuredBlanket"]);
        Assert.Equal("No", data.Values["GL.PrimaryNonContributory"]);
        Assert.Equal("LLC", data.Values["Insured.FormOfBusiness"]);
        Assert.Equal("Logging and Lumbering", data.Values["Submission.DescriptionOfOperations"]);
        Assert.Equal("LLGL-000007-00", data.Values["Policy.PreviousPolicyNumber"]);
        Assert.Equal("B1098P250523", data.Values["Program.Umr"]);
    }

    [Fact]
    public void Apply_BuildsClassificationRowsWithRatedPremium_SkippingDeletedRows()
    {
        var data = new DocumentMergeData();

        GeneralLiabilityMergeData.Apply(data, BuildSubmission(), BuildSnapshot(), [], null);

        var row = Assert.Single(data.RepeatingValues["GLClassifications"]);
        Assert.Equal("97111", row["ClassCode"]);
        Assert.Equal(135_000m, row["Exposure"]);
        Assert.Equal(4215.41m, row["Premium"]);
    }

    [Fact]
    public void Apply_ListsOptionalEndorsementsFromTheRatingSnapshot()
    {
        var data = new DocumentMergeData();

        GeneralLiabilityMergeData.Apply(data, BuildSubmission(), BuildSnapshot(), [], null);

        var rows = data.RepeatingValues["OptionalEndorsements"];
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => (string?)r["EndorsementName"] == "Blanket Additional Insured" && (decimal?)r["EndorsementPremium"] == 250m);
        Assert.Contains(rows, r => (string?)r["EndorsementName"] == "Logging & Lumbering Endorsement");
        Assert.Equal(500m, data.Values["GL.OptionalEndorsementPremium"]);
    }

    [Fact]
    public void Apply_ListsFeeLinesAndTotal()
    {
        var data = new DocumentMergeData();
        var fees = new List<InvoiceLine>
        {
            new() { Id = 2, FeeDisplayName = "Georgia State Tax", FeeCategory = "Tax", Amount = 208.60m },
            new() { Id = 1, FeeDisplayName = "LL Surplus Lines Policy Fee", FeeCategory = "PolicyFee", Amount = 250m },
        };

        GeneralLiabilityMergeData.Apply(data, BuildSubmission(), null, fees, null);

        var rows = data.RepeatingValues["Fees"];
        Assert.Equal("LL Surplus Lines Policy Fee", rows[0]["FeeName"]);
        Assert.Equal("Georgia State Tax", rows[1]["FeeName"]);
        Assert.Equal(458.60m, data.Values["Policy.FeesTotal"]);
    }

    [Fact]
    public void Apply_WithNoGlData_LeavesFieldsEmptyWithoutThrowing()
    {
        var data = new DocumentMergeData();
        var submission = new Submission { Insured = new Insured() };

        GeneralLiabilityMergeData.Apply(data, submission, null, [], null);

        Assert.Null(data.Values["GL.EachOccurrence"]);
        Assert.Null(data.Values["Insured.FormOfBusiness"]);
        Assert.Empty(data.RepeatingValues["GLClassifications"]);
        Assert.Empty(data.RepeatingValues["Fees"]);
        Assert.Null(data.Values["GL.OptionalEndorsementPremium"]);
    }

    [Fact]
    public void Apply_FillsBlankClassWordingAndDefaultsLocationToMailingAddress()
    {
        var data = new DocumentMergeData();
        var submission = new Submission
        {
            Insured = new Insured { AddressLine1 = "100 Test Mill Rd", City = "Waycross", State = "GA", ZipCode = "31501" },
        };
        submission.GLClassifications.Add(new SubmissionGLClassification { LocationNumber = 1, ClassCode = "97111", Exposure = 500_000m });
        submission.GLCoverages = new SubmissionGLCoverages { EachOccurrence = 1_000_000m };

        GeneralLiabilityMergeData.Apply(data, submission, null, [], null);

        Assert.Equal(100_000m, data.Values["GL.DamageToRentedPremises"]);

        var classRow = Assert.Single(data.RepeatingValues["GLClassifications"]);
        Assert.Equal("Logging and Lumbering", classRow["ClassDescription"]);
        Assert.Equal("Logging and Lumbering", data.Values["Submission.DescriptionOfOperations"]);
        var location = Assert.Single(data.RepeatingValues["Locations"]);
        Assert.Equal(1, location["LocationNumber"]);
        Assert.Equal("100 Test Mill Rd, Waycross, GA 31501", location["FullAddress"]);
    }

    [Fact]
    public void MergedDecTable_RendersLocationAndClassRows()
    {
        var data = new DocumentMergeData();
        GeneralLiabilityMergeData.Apply(data, BuildSubmission(), BuildSnapshot(), [], null);

        var html = new DocumentMergeService().MergeText(
            "{{#Locations}}{{LocationNumber}}: {{FullAddress}};{{/Locations}}" +
            "{{#GLClassifications}}{{ClassCode}} {{Premium | currency}};{{/GLClassifications}}" +
            "Occ {{GL.EachOccurrence | currency}}",
            data);

        Assert.Equal("1: 690 Bunn Road, Forsyth, GA 31029;97111 $4,215.41;Occ $1,000,000.00", html);
    }
}
