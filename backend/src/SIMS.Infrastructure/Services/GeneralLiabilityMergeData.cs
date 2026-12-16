using System.Text.Json;
using SIMS.Application.Common;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;

namespace SIMS.Infrastructure.Services;

/// <summary>
/// Adds the General Liability merge fields (limits, classifications, locations, optional
/// endorsements, fee lines, UMR, prior policy number) that GL dec pages and schedules need.
/// The values already live on the submission, the bound rating snapshot and the invoice;
/// this only exposes them to policy documents.
/// </summary>
public static class GeneralLiabilityMergeData
{
    public const string ClassificationsBlock = "GLClassifications";
    public const string LocationsBlock = "Locations";
    public const string EndorsementsBlock = "OptionalEndorsements";
    public const string FeesBlock = "Fees";

    public static void Apply(
        DocumentMergeData data,
        Submission submission,
        QuoteRatingSnapshot? ratingSnapshot,
        IReadOnlyList<InvoiceLine> feeLines,
        string? londonUmr)
    {
        var values = data.Values;
        var gl = submission.GLCoverages;

        values["GL.EachOccurrence"] = gl?.EachOccurrence;
        values["GL.GeneralAggregate"] = gl?.GeneralAggregate;
        values["GL.ProductsCompletedOps"] = gl?.ProductsCompletedOps;
        values["GL.PersonalAndAdvInjury"] = gl?.PersonalAndAdvInjury;
        values["GL.DamageToRentedPremises"] = gl == null ? null : gl.DamageToRentedPremises is > 0 ? gl.DamageToRentedPremises : GlClassCodes.DefaultDamageToRentedPremises;
        values["GL.MedicalExpense"] = gl?.MedicalExpense;
        values["GL.LoggingLumberingLimit"] = gl?.LoggingLumberingLimit is > 0 ? gl.LoggingLumberingLimit : null;
        values["GL.AdditionalInsuredBlanket"] = YesNo(gl?.AiBlanket);
        values["GL.AdditionalInsuredCount"] = gl?.AiIndividualCount ?? 0;
        values["GL.WaiverOfSubrogationBlanket"] = YesNo(gl?.WosBlanket);
        values["GL.WaiverOfSubrogationCount"] = gl?.WosIndividualCount ?? 0;
        values["GL.PrimaryNonContributory"] = YesNo(gl?.PrimaryNonContributory);
        values["GL.Terrorism"] = YesNo(gl?.IncludeTria);

        values["Insured.FormOfBusiness"] = FormatEntityType(submission.Insured?.EntityType);
        var activeClasses = submission.GLClassifications.Where(c => !c.IsDeleted).ToList();
        // Business description falls back to the rated class wording when no operations text was entered.
        values["Submission.DescriptionOfOperations"] = !string.IsNullOrWhiteSpace(submission.DescriptionOfOperations)
            ? submission.DescriptionOfOperations
            : JoinOrNull(activeClasses
                .Select(c => GlClassCodes.DescriptionOrDefault(c.ClassCode, c.Description))
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase));
        values["Policy.PreviousPolicyNumber"] = submission.RenewingPolicy?.PolicyNumber;
        values["Program.Umr"] = londonUmr;

        var lines = ratingSnapshot?.Lines.Where(l => !l.IsDeleted).ToList() ?? [];

        data.RepeatingValues[ClassificationsBlock] = activeClasses
            .OrderBy(c => c.LocationNumber)
            .ThenBy(c => c.ClassCode)
            .Select(c => Row(
                ("LocationNumber", c.LocationNumber),
                ("ClassCode", c.ClassCode),
                ("ClassDescription", GlClassCodes.DescriptionOrDefault(c.ClassCode, c.Description)),
                ("PremiumBasis", c.PremiumBasis),
                ("Exposure", c.Exposure),
                ("Premium", lines.FirstOrDefault(l => l.ExposureRef == $"GL-{c.LocationNumber:D3}-{c.ClassCode}")?.LinePremium)))
            .ToList();

        var locationRows = submission.Locations
            .Where(l => !l.IsDeleted)
            .OrderBy(l => l.LocationNumber)
            .Select(l => Row(
                ("LocationNumber", l.LocationNumber),
                ("Address", l.Address),
                ("City", l.City),
                ("State", l.State),
                ("ZipCode", l.ZipCode),
                ("County", l.County),
                ("FullAddress", string.Join(", ", new[] { l.Address, l.City, JoinStateZip(l.State, l.ZipCode) }
                    .Where(p => !string.IsNullOrWhiteSpace(p))))))
            .ToList();
        // No scheduled locations: location 1 is the insured's mailing address, as on a paper application.
        if (locationRows.Count == 0 && submission.Insured is { } insured && !string.IsNullOrWhiteSpace(insured.AddressLine1))
        {
            var street = string.Join(" ", new[] { insured.AddressLine1, insured.AddressLine2 }.Where(p => !string.IsNullOrWhiteSpace(p)));
            locationRows.Add(Row(
                ("LocationNumber", 1),
                ("Address", street),
                ("City", insured.City),
                ("State", insured.State),
                ("ZipCode", insured.ZipCode),
                ("County", insured.County),
                ("FullAddress", string.Join(", ", new[] { street, insured.City, JoinStateZip(insured.State, insured.ZipCode) }
                    .Where(p => !string.IsNullOrWhiteSpace(p))))));
        }
        data.RepeatingValues[LocationsBlock] = locationRows;

        var endorsementRows = lines
            .Where(l => l.ExposureRef.StartsWith("GL-END-", StringComparison.Ordinal)
                     || l.ExposureRef.StartsWith("ADDINT-", StringComparison.Ordinal)
                     || l.ExposureRef == "GL-TRIA")
            .OrderBy(l => l.ExposureRef, StringComparer.Ordinal)
            .Select(l => Row(
                ("EndorsementName", EndorsementName(l)),
                ("EndorsementPremium", l.LinePremium)))
            .ToList();
        data.RepeatingValues[EndorsementsBlock] = endorsementRows;
        values["GL.OptionalEndorsementPremium"] = endorsementRows.Count == 0
            ? null
            : endorsementRows.Sum(r => (decimal)r["EndorsementPremium"]!);

        data.RepeatingValues[FeesBlock] = feeLines
            .OrderBy(f => f.Id)
            .Select(f => Row(
                ("FeeName", f.FeeDisplayName),
                ("FeeCategory", f.FeeCategory),
                ("FeeAmount", f.Amount)))
            .ToList();
        values["Policy.FeesTotal"] = feeLines.Count == 0 ? null : feeLines.Sum(f => f.Amount);
    }

    private static string EndorsementName(QuoteRatingLine line)
    {
        if (line.ExposureRef == "GL-TRIA")
            return "Terrorism (TRIA)";

        string? type = null;
        var blanket = false;
        try
        {
            using var doc = JsonDocument.Parse(line.Inputs);
            if (doc.RootElement.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String)
                type = t.GetString();
            if (doc.RootElement.TryGetProperty("blanket", out var b) && b.ValueKind == JsonValueKind.True)
                blanket = true;
        }
        catch (JsonException)
        {
            // Fall through to the exposure ref.
        }

        var name = string.IsNullOrWhiteSpace(type) ? line.ExposureRef : type!;
        return blanket ? $"Blanket {name}" : name;
    }

    private static string? YesNo(bool? value) => value == null ? null : value.Value ? "Yes" : "No";

    private static string? FormatEntityType(BusinessEntityType? type) => type switch
    {
        null or BusinessEntityType.Unknown => null,
        BusinessEntityType.SoleProprietor => "Sole Proprietor",
        BusinessEntityType.LLC => "LLC",
        _ => type.ToString(),
    };

    private static string? JoinOrNull(IEnumerable<string?> parts)
    {
        var joined = string.Join("; ", parts);
        return joined.Length == 0 ? null : joined;
    }

    private static string? JoinStateZip(string? state, string? zip)
    {
        var joined = string.Join(" ", new[] { state, zip }.Where(p => !string.IsNullOrWhiteSpace(p)));
        return joined.Length == 0 ? null : joined;
    }

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] cells)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in cells)
            row[key] = value;
        return row;
    }
}
