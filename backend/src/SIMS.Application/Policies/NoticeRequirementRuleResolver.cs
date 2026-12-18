using SIMS.Domain.Entities;
using SIMS.Domain.Enums;

namespace SIMS.Application.Policies;

/// <summary>
/// Picks the statutory notice rule for a notice: same state and notice type, in force on the
/// mailing date, matching line (or all lines) and reason scope (or Any). The most specific match
/// wins: a line-specific rule beats an all-lines rule, then a reason-specific rule beats Any.
/// </summary>
public static class NoticeRequirementRuleResolver
{
    private static readonly Dictionary<string, string> StateCodesByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Alabama"] = "AL",
        ["Alaska"] = "AK",
        ["Arizona"] = "AZ",
        ["Arkansas"] = "AR",
        ["California"] = "CA",
        ["Colorado"] = "CO",
        ["Connecticut"] = "CT",
        ["Delaware"] = "DE",
        ["District of Columbia"] = "DC",
        ["Florida"] = "FL",
        ["Georgia"] = "GA",
        ["Hawaii"] = "HI",
        ["Idaho"] = "ID",
        ["Illinois"] = "IL",
        ["Indiana"] = "IN",
        ["Iowa"] = "IA",
        ["Kansas"] = "KS",
        ["Kentucky"] = "KY",
        ["Louisiana"] = "LA",
        ["Maine"] = "ME",
        ["Maryland"] = "MD",
        ["Massachusetts"] = "MA",
        ["Michigan"] = "MI",
        ["Minnesota"] = "MN",
        ["Mississippi"] = "MS",
        ["Missouri"] = "MO",
        ["Montana"] = "MT",
        ["Nebraska"] = "NE",
        ["Nevada"] = "NV",
        ["New Hampshire"] = "NH",
        ["New Jersey"] = "NJ",
        ["New Mexico"] = "NM",
        ["New York"] = "NY",
        ["North Carolina"] = "NC",
        ["North Dakota"] = "ND",
        ["Ohio"] = "OH",
        ["Oklahoma"] = "OK",
        ["Oregon"] = "OR",
        ["Pennsylvania"] = "PA",
        ["Rhode Island"] = "RI",
        ["South Carolina"] = "SC",
        ["South Dakota"] = "SD",
        ["Tennessee"] = "TN",
        ["Texas"] = "TX",
        ["Utah"] = "UT",
        ["Vermont"] = "VT",
        ["Virginia"] = "VA",
        ["Washington"] = "WA",
        ["West Virginia"] = "WV",
        ["Wisconsin"] = "WI",
        ["Wyoming"] = "WY",
    };

    /// <summary>Insured states are stored as either a 2-letter code or a full name; rules are keyed by code.</summary>
    public static string ToStateCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var trimmed = value.Trim();
        if (trimmed.Length == 2) return trimmed.ToUpperInvariant();
        return StateCodesByName.TryGetValue(trimmed, out var code) ? code : trimmed.ToUpperInvariant();
    }

    public static bool IsNonPaymentReason(string? reasonCode) =>
        !string.IsNullOrWhiteSpace(reasonCode) && reasonCode.Trim().StartsWith("NP-", StringComparison.OrdinalIgnoreCase);

    public static NoticeRequirementRule? Resolve(
        IEnumerable<NoticeRequirementRule> candidates,
        string? stateCode,
        NoticeRuleType noticeType,
        PolicyLineOfBusiness lineOfBusiness,
        bool isNonPayment,
        DateOnly asOf)
    {
        if (string.IsNullOrWhiteSpace(stateCode))
            return null;
        var state = ToStateCode(stateCode);
        var scope = isNonPayment ? NoticeRuleReasonScope.NonPayment : NoticeRuleReasonScope.OtherThanNonPayment;

        return candidates
            .Where(r => r.IsActive && !r.IsDeleted
                && string.Equals(r.StateCode, state, StringComparison.OrdinalIgnoreCase)
                && r.NoticeType == noticeType
                && r.EffectiveDate <= asOf
                && (r.ExpirationDate == null || r.ExpirationDate >= asOf)
                && (r.LineOfBusiness == null || r.LineOfBusiness == lineOfBusiness)
                && (r.ReasonScope == NoticeRuleReasonScope.Any || r.ReasonScope == scope))
            .OrderByDescending(r => r.LineOfBusiness != null)
            .ThenByDescending(r => r.ReasonScope != NoticeRuleReasonScope.Any)
            .ThenByDescending(r => r.EffectiveDate)
            .FirstOrDefault();
    }

    /// <summary>Null when the requested days meet the rule; otherwise the reason they don't.</summary>
    public static string? CheckDays(NoticeRequirementRule rule, int noticeDays, int mailingDays)
    {
        var problems = new List<string>();
        if (noticeDays < rule.MinimumNoticeDays)
            problems.Add($"{noticeDays} notice days is below the {rule.StateCode} minimum of {rule.MinimumNoticeDays}");
        if (mailingDays < rule.MinimumMailingDays)
            problems.Add($"{mailingDays} mailing days is below the {rule.StateCode} minimum of {rule.MinimumMailingDays}");
        if (problems.Count == 0)
            return null;
        var cite = string.IsNullOrWhiteSpace(rule.Citation) ? "" : $" ({rule.Citation})";
        return string.Join("; ", problems) + cite + ".";
    }
}
