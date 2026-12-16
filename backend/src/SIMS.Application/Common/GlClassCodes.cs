namespace SIMS.Application.Common;

/// <summary>
/// Descriptions for the GL class codes SIMS rates (same list as the submission class picker).
/// Used to fill a classification's description when none was entered, so dec pages and
/// proposals never print a class code without its wording.
/// </summary>
public static class GlClassCodes
{
    private static readonly IReadOnlyDictionary<string, string> Descriptions = new Dictionary<string, string>
    {
        ["97111"] = "Logging and Lumbering",
        ["99793"] = "Truckers – Common/Contract",
        ["43822"] = "Forestry Services",
        ["49451"] = "Vacant Land – Other",
        ["61226"] = "Buildings/Premises – Office NOC",
        ["61224"] = "Buildings/Premises – Office (Emp)",
        ["91581"] = "Sub-contracted Work",
        ["91590"] = "Contractors Permanent Yard",
        ["94007"] = "Excavation",
        ["95410"] = "Grading of Land",
        ["58873"] = "Saw Mills or Planing Mills",
        ["59738"] = "Tie, Post or Pole Yard",
        ["45819"] = "Lumberyards",
        ["61212"] = "Buildings/Premises – Bank/Office (LRO)",
    };

    /// <summary>Damage to premises rented to you limit when none is entered (ISO standard; Jeremiah 2026-12-16).</summary>
    public const decimal DefaultDamageToRentedPremises = 100_000m;

    public static string? DescriptionFor(string? classCode)
        => classCode != null && Descriptions.TryGetValue(classCode.Trim(), out var d) ? d : null;

    /// <summary>The entered description, or the standard wording for the class code when blank.</summary>
    public static string? DescriptionOrDefault(string? classCode, string? description)
        => string.IsNullOrWhiteSpace(description) ? DescriptionFor(classCode) : description.Trim();
}
