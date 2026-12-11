using System.Net;
using System.Text.RegularExpressions;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Claims;
using SIMS.Domain.Entities;

namespace SIMS.Infrastructure.Services;

/// <summary>
/// Merge fields for the Doc Library "Loss Run" policy template: a header (carrier, term,
/// policy type, line of business, risk state, valuation date, agency) plus one row per claim
/// in the {{#LossRunClaims}} … {{/LossRunClaims}} repeat block, and column totals.
/// Free text is HTML-encoded because loss-run templates are HTML.
/// </summary>
public static class LossRunMergeData
{
    public const string ClaimsBlock = "LossRunClaims";

    public static void Apply(DocumentMergeData data, LossRunDto run, Policy policy, DateTime generatedAtLocal)
    {
        var d = data.Values;
        var submission = policy.Submission;
        var insured = submission?.Insured;
        var agent = submission?.Agent;
        var agentLocation = agent?.Locations?.Where(l => !l.IsDeleted).OrderByDescending(l => l.IsPrimary).FirstOrDefault();
        var riskLocation = submission?.Locations?
            .Where(l => !l.IsDeleted)
            .OrderByDescending(l => l.IsPrimary)
            .ThenBy(l => l.LocationNumber)
            .FirstOrDefault();

        d["LossRun.AsOfDate"] = run.AsOfDate;
        d["LossRun.GeneratedAt"] = generatedAtLocal.ToString("MM/dd/yyyy HH:mm:ss");
        d["LossRun.PolicyNumber"] = Encode(policy.PolicyNumber);
        d["LossRun.InsuredName"] = Encode(insured?.DisplayName ?? run.InsuredName);
        d["LossRun.CarrierName"] = Encode(policy.Carrier?.Name);
        d["LossRun.Term"] = $"{policy.EffectiveDate:MM/dd/yyyy} - {policy.ExpirationDate:MM/dd/yyyy}";
        d["LossRun.EffectiveDate"] = policy.EffectiveDate;
        d["LossRun.ExpirationDate"] = policy.ExpirationDate;
        d["LossRun.PolicyType"] = policy.PolicyTermNumber > 1 ? "Renewal" : "New";
        d["LossRun.LineOfBusiness"] = SplitWords(policy.LineOfBusiness.ToString());
        d["LossRun.ProgramName"] = Encode(policy.Program?.Name);
        d["LossRun.RiskState"] = riskLocation?.State ?? insured?.State ?? string.Empty;

        d["LossRun.AgencyName"] = Encode(agent == null
            ? null
            : string.IsNullOrWhiteSpace(agentLocation?.Name)
                ? agent.AgencyName ?? agent.Name
                : $"{agent.AgencyName ?? agent.Name} - {agentLocation!.Name}");
        d["LossRun.AgencyAddressLine1"] = Encode(agentLocation?.AddressLine1);
        d["LossRun.AgencyAddressLine2"] = Encode(agentLocation?.AddressLine2);
        d["LossRun.AgencyCityStateZip"] = Encode(CityStateZip(agentLocation?.City, agentLocation?.State, agentLocation?.ZipCode));

        var claims = run.Claims.OrderBy(c => c.DateOfLoss).ThenBy(c => c.ClaimNumber).ToList();
        d["LossRun.ClaimCount"] = claims.Count;
        d["LossRun.OpenCount"] = run.OpenCount;
        d["LossRun.ClosedCount"] = run.ClosedCount;
        d["LossRun.NoClaimsText"] = claims.Count == 0
            ? $"No claims reported as of {run.AsOfDate:MM/dd/yyyy}."
            : string.Empty;
        d["LossRun.TotalRecovery"] = claims.Sum(c => c.Recovery);
        d["LossRun.TotalPaid"] = claims.Sum(c => c.Paid);
        d["LossRun.TotalExpense"] = claims.Sum(c => c.Expense);
        d["LossRun.TotalReserve"] = claims.Sum(c => c.Reserved);
        d["LossRun.TotalIncurred"] = claims.Sum(c => c.Incurred);

        data.RepeatingValues[ClaimsBlock] = claims
            .Select(c => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["ControlNo"] = Encode(c.Account),
                ["ClaimNumber"] = Encode(FirstNonBlank(c.CarrierClaimNumber, c.TpaClaimNumber, c.ClaimNumber)),
                ["SimsClaimNumber"] = Encode(c.ClaimNumber),
                ["Claimant"] = Encode(c.ClaimantName),
                ["DateOfLoss"] = c.DateOfLoss,
                ["ReportDate"] = c.ReportDate,
                ["ClosedDate"] = c.ClosedDate,
                ["Coverage"] = Encode(FirstNonBlank(c.CoverageType, c.ClaimTypeDesc)),
                ["Status"] = c.Status.ToString(),
                ["Description"] = Encode(FirstNonBlank(c.Description, c.LossCause)),
                ["Adjuster"] = Encode(c.AdjusterName),
                ["Recovery"] = c.Recovery,
                ["Paid"] = c.Paid,
                ["Expense"] = c.Expense,
                ["Reserve"] = c.Reserved,
                ["Incurred"] = c.Incurred,
            })
            .ToList();
    }

    private static string Encode(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : WebUtility.HtmlEncode(value.Trim());

    private static string? FirstNonBlank(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string SplitWords(string value)
        => Regex.Replace(value, "(?<=[a-z])(?=[A-Z])", " ");

    private static string CityStateZip(string? city, string? state, string? zip)
    {
        var stateZip = string.Join(" ", new[] { state, zip }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return string.Join(", ", new[] { city, stateZip }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }
}
