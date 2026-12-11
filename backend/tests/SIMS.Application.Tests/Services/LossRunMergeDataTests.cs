using SIMS.Application.Common;
using SIMS.Application.DTOs.Claims;
using SIMS.Application.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Enums;
using SIMS.Infrastructure.Services;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class LossRunMergeDataTests
{
    private static Policy BuildPolicy() => new()
    {
        PolicyNumber = "GL-26-00001-01",
        EffectiveDate = new DateOnly(2026, 1, 24),
        ExpirationDate = new DateOnly(2027, 1, 24),
        PolicyTermNumber = 1,
        LineOfBusiness = PolicyLineOfBusiness.GeneralLiability,
        Carrier = new Carrier { Name = "Test Carrier" },
        Submission = new Submission
        {
            Insured = new Insured { InsuredType = InsuredType.Commercial, CompanyName = "Test Logging & Sons", State = "AL" },
            Locations =
            {
                new SubmissionLocation { LocationNumber = 2, State = "TN" },
                new SubmissionLocation { LocationNumber = 1, State = "GA", IsPrimary = true },
            },
            Agent = new Agent
            {
                Name = "Agent",
                AgencyName = "Test Agency",
                Locations = { new AgentLocation { Name = "Main", AddressLine1 = "1 Main St", City = "Rome", State = "GA", ZipCode = "30161", IsPrimary = true } },
            },
        },
    };

    private static LossRunDto BuildRun() => new()
    {
        AsOfDate = new DateOnly(2026, 6, 4),
        OpenCount = 1,
        ClosedCount = 1,
        Claims =
        [
            new ClaimListItemDto
            {
                ClaimNumber = "CLM-2", CarrierClaimNumber = "222610-C-1", Account = "33827",
                DateOfLoss = new DateOnly(2026, 8, 22), Status = ClaimStatus.Open, CoverageType = "GL",
                ClaimantName = "A <Claimant>", Description = "Slip & fall",
                Paid = 4357.28m, Expense = 750m, Reserved = 120300m, Incurred = 125407.28m,
            },
            new ClaimListItemDto
            {
                ClaimNumber = "CLM-1", Account = "33827",
                DateOfLoss = new DateOnly(2026, 5, 21), Status = ClaimStatus.Closed, LossCause = "Property damage",
                Expense = 600m, Incurred = 600m, Recovery = 50m,
            },
        ],
    };

    [Fact]
    public void Apply_builds_header_rows_and_totals()
    {
        var data = new DocumentMergeData();
        LossRunMergeData.Apply(data, BuildRun(), BuildPolicy(), new DateTime(2026, 6, 23, 16, 25, 37));

        var v = data.Values;
        Assert.Equal("01/24/2026 - 01/24/2027", v["LossRun.Term"]);
        Assert.Equal("New", v["LossRun.PolicyType"]);
        Assert.Equal("General Liability", v["LossRun.LineOfBusiness"]);
        Assert.Equal("GA", v["LossRun.RiskState"]);
        Assert.Equal("Test Logging &amp; Sons", v["LossRun.InsuredName"]);
        Assert.Equal("Test Agency - Main", v["LossRun.AgencyName"]);
        Assert.Equal("Rome, GA 30161", v["LossRun.AgencyCityStateZip"]);
        Assert.Equal("06/23/2026 16:25:37", v["LossRun.GeneratedAt"]);
        Assert.Equal(125407.28m + 600m, v["LossRun.TotalIncurred"]);
        Assert.Equal(50m, v["LossRun.TotalRecovery"]);
        Assert.Equal(string.Empty, v["LossRun.NoClaimsText"]);

        var rows = data.RepeatingValues[LossRunMergeData.ClaimsBlock];
        Assert.Equal(2, rows.Count);
        Assert.Equal("CLM-1", rows[0]["ClaimNumber"]);          // oldest loss first; falls back to SIMS number
        Assert.Equal("Property damage", rows[0]["Description"]); // falls back to loss cause
        Assert.Equal("222610-C-1", rows[1]["ClaimNumber"]);      // carrier claim number preferred
        Assert.Equal("A &lt;Claimant&gt;", rows[1]["Claimant"]);
        Assert.Equal("Open", rows[1]["Status"]);
    }

    [Fact]
    public void Template_merge_renders_rows_and_no_claims_text()
    {
        var merge = new DocumentMergeService();
        const string template = "{{LossRun.NoClaimsText}}{{#LossRunClaims}}<tr><td>{{ClaimNumber}}</td><td>{{Paid|currency}}</td></tr>{{/LossRunClaims}}<b>{{LossRun.TotalPaid|currency}}</b>";

        var data = new DocumentMergeData();
        LossRunMergeData.Apply(data, BuildRun(), BuildPolicy(), DateTime.Now);
        var html = merge.MergeHtml(template, data);
        Assert.Contains("<td>222610-C-1</td><td>$4,357.28</td>", html);
        Assert.Contains("<b>$4,357.28</b>", html);

        var empty = new DocumentMergeData();
        LossRunMergeData.Apply(empty, new LossRunDto { AsOfDate = new DateOnly(2026, 6, 4) }, BuildPolicy(), DateTime.Now);
        Assert.StartsWith("No claims reported as of 06/04/2026.", merge.MergeHtml(template, empty));
    }
}
