using System.Globalization;
using System.Text.Json;
using SIMS.Application.Common;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Accounting;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;

namespace SIMS.Infrastructure.Services;

/// <summary>
/// Builds the merge fields a quote proposal template can use. Proposals are Doc Library
/// templates (picked per program / carrier / line / state on the Proposal Documents setup),
/// so nothing about the layout lives in code: this only exposes quote data as {{tags}}.
/// It reuses the policy-document tag names (Insured.*, Quote.*, GL.*, GLClassifications,
/// Fees, PolicyForms …) so the same field means the same thing in every template.
/// </summary>
public static class ProposalMergeData
{
    public const string ConditionsBlock = "QuoteConditions";
    public const string LossPayeesBlock = "LossPayees";

    public static DocumentMergeData Build(
        Quote quote,
        QuoteRatingSnapshot? snapshot,
        IReadOnlyList<InvoiceLine> feeLines,
        IReadOnlyList<QuotePolicyFormSelection> forms,
        string? londonUmr,
        DateOnly today)
    {
        var data = new DocumentMergeData();
        var d = data.Values;
        var submission = quote.Submission;
        var insured = submission.Insured;
        var carrier = quote.Carrier;
        var agent = submission.Agent;
        var underwriter = submission.Underwriter;
        var lines = snapshot?.Lines.Where(l => !l.IsDeleted).ToList() ?? [];

        // ── General ─────────────────────────────────────────────────────────
        d["TodayDate"] = today;
        d["CompanyName"] = "Specialty Market Managers";

        // ── Quote ───────────────────────────────────────────────────────────
        d["Quote.QuoteNumber"] = quote.QuoteNumber;
        d["Quote.PolicyNumber"] = quote.PolicyNumber;
        d["Quote.EffectiveDate"] = quote.EffectiveDate;
        d["Quote.ExpirationDate"] = quote.ExpirationDate;
        d["Quote.PremiumAmount"] = quote.PremiumAmount;
        d["Quote.TaxesAndFees"] = quote.TaxesAndFees;
        d["Quote.TotalPremium"] = quote.TotalPremium;
        d["Quote.CoverageDescription"] = quote.CoverageDescription;
        d["Quote.Deductible"] = quote.Deductible;
        d["Quote.Limit"] = quote.Limit;
        d["Quote.UninsuredMotoristLimit"] = quote.UninsuredMotoristLimit;
        d["Quote.MedicalPaymentsLimit"] = quote.MedicalPaymentsLimit;
        d["Quote.LineOfBusiness"] = LineOfBusinessLabel(quote.LineOfBusiness);
        d["QuoteNumber"] = quote.QuoteNumber;
        d["PolicyNumber"] = quote.PolicyNumber ?? string.Empty;
        d["EffectiveDate"] = quote.EffectiveDate;
        d["ExpirationDate"] = quote.ExpirationDate;
        d["LineOfBusiness"] = LineOfBusinessLabel(quote.LineOfBusiness);

        // ── Insured ─────────────────────────────────────────────────────────
        var cityStateZip = JoinCityStateZip(insured.City, insured.State, insured.ZipCode);
        d["Insured.DisplayName"] = insured.DisplayName;
        d["Insured.Name"] = insured.DisplayName;
        d["Insured.CompanyName"] = insured.CompanyName;
        d["Insured.Dba"] = insured.Dba;
        d["Insured.DbaLine"] = string.IsNullOrWhiteSpace(insured.Dba) ? null : $"dba {insured.Dba.Trim()}";
        d["Insured.FirstName"] = insured.FirstName;
        d["Insured.LastName"] = insured.LastName;
        d["Insured.AddressLine1"] = insured.AddressLine1;
        d["Insured.AddressLine2"] = insured.AddressLine2;
        d["Insured.City"] = insured.City;
        d["Insured.State"] = insured.State;
        d["Insured.ZipCode"] = insured.ZipCode;
        d["Insured.CityStateZip"] = cityStateZip;
        d["Insured.FullAddress"] = JoinNonEmpty(", ", insured.AddressLine1, insured.AddressLine2, cityStateZip);
        d["Insured.Email"] = insured.Email;
        d["Insured.Phone"] = insured.Phone;
        d["InsuredName"] = insured.DisplayName;

        // ── Carrier / agent / underwriter ───────────────────────────────────
        d["Carrier.Name"] = carrier.Name;
        d["Carrier.Naic"] = carrier.Naic;
        d["Carrier.AmBestRating"] = carrier.AmBestRating;
        d["CarrierName"] = carrier.Name;

        d["Agent.Name"] = agent?.Name;
        d["Agent.Agency"] = agent?.AgencyName;
        d["Agent.Email"] = agent?.Email;
        d["Agent.Phone"] = agent?.Phone;
        d["AgentName"] = agent?.Name ?? string.Empty;
        d["AgentAgency"] = agent?.AgencyName ?? string.Empty;

        d["Underwriter.Name"] = underwriter?.FullName;
        d["Underwriter.Email"] = underwriter?.Email;
        d["UnderwriterName"] = underwriter?.FullName ?? string.Empty;
        d["UnderwriterEmail"] = underwriter?.Email ?? string.Empty;

        d["Submission.SubmissionNumber"] = submission.SubmissionNumber;

        // ── Locations summary ───────────────────────────────────────────────
        var locations = submission.Locations.Where(l => !l.IsDeleted).OrderBy(l => l.LocationNumber).ToList();
        var states = locations
            .Select(l => l.State?.Trim().ToUpperInvariant())
            .Prepend(insured.State?.Trim().ToUpperInvariant())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct()
            .ToList();
        d["Locations.Count"] = Math.Max(locations.Count, 1);
        d["Locations.States"] = string.Join(" · ", states);

        // ── GL (limits, classifications, locations, fees, UMR) ──────────────
        // Same fields the GL dec pages use; empty when the quote has no GL data.
        GeneralLiabilityMergeData.Apply(data, submission, snapshot, feeLines, londonUmr);
        AddClassificationDetail(data, submission, lines, snapshot);

        // ── Optional endorsements (any line) ────────────────────────────────
        var endorsementRows = lines
            .Where(IsEndorsementLine)
            .OrderBy(l => l.ExposureRef, StringComparer.Ordinal)
            .Select(l => Row(
                ("EndorsementName", EndorsementName(l)),
                ("EndorsementDetail", EndorsementDetail(l, submission)),
                ("EndorsementStatus", "Included"),
                ("EndorsementPremium", l.LinePremium)))
            .ToList();
        data.RepeatingValues[GeneralLiabilityMergeData.EndorsementsBlock] = endorsementRows;
        var endorsementTotal = endorsementRows.Sum(r => (decimal)r["EndorsementPremium"]!);
        d["GL.OptionalEndorsementPremium"] = endorsementRows.Count == 0 ? null : endorsementTotal;
        d["OptionalEndorsements.Count"] = endorsementRows.Count;

        // ── Proposal totals ─────────────────────────────────────────────────
        var premium = quote.PremiumAmount != 0m ? quote.PremiumAmount : snapshot?.GrandTotalPremium ?? 0m;
        var feesTotal = feeLines.Sum(f => f.Amount);
        d["Proposal.Number"] = quote.QuoteNumber;
        d["Proposal.Date"] = today;
        d["Proposal.ValidUntil"] = today.AddDays(30);
        d["Proposal.Year"] = quote.EffectiveDate.Year.ToString(CultureInfo.InvariantCulture);
        d["Proposal.Premium"] = premium;
        d["Proposal.BasePremium"] = premium - endorsementTotal;
        ReconcileClassTotals(data, premium - endorsementTotal);
        d["Proposal.EndorsementPremium"] = endorsementTotal;
        d["Proposal.FeesTotal"] = feesTotal;
        d["Proposal.TotalCost"] = premium + feesTotal;
        d["TotalPremium"] = premium + feesTotal;
        d["NetPremium"] = premium;
        d["TaxesAndFees"] = feesTotal;

        // ── Quote conditions (UW write-up subjectivities) ───────────────────
        data.RepeatingValues[ConditionsBlock] = (quote.UWWriteup?.Conditions ?? [])
            .Where(c => !c.IsDeleted && !string.IsNullOrWhiteSpace(c.Text))
            .OrderBy(c => c.SortOrder)
            .Select(c => Row(("ConditionText", c.Text.Trim())))
            .ToList();

        // ── Forms selected on the quote ─────────────────────────────────────
        var formRows = forms
            .Where(f => f.IsIncluded && !f.IsDeleted)
            .OrderBy(f => f.SequenceOrder)
            .Select(f => Row(
                ("FormNumber", f.PolicyFormTemplate.FormNumber),
                ("FormName", f.PolicyFormTemplate.Name),
                ("EditionDate", string.IsNullOrWhiteSpace(f.PolicyFormTemplate.EditionDate) ? "—" : f.PolicyFormTemplate.EditionDate),
                ("Status", "Included")))
            .ToList();
        data.RepeatingValues["PolicyForms"] = formRows;
        d["PolicyForms.Count"] = formRows.Count;

        // ── Inland Marine ───────────────────────────────────────────────────
        AddInlandMarine(data, quote, snapshot, lines);

        // ── Additional interests / vehicles (same shape as policy documents) ─
        data.RepeatingValues["AdditionalInterests"] = submission.AdditionalInterests
            .Where(i => !i.IsDeleted && i.LineOfBusiness == quote.LineOfBusiness)
            .OrderBy(i => i.Name)
            .Select(i => Row(
                ("Name", i.Name),
                ("Address", JoinNonEmpty(", ", i.AddressLine1, i.AddressLine2, JoinCityStateZip(i.City, i.State, i.ZipCode))),
                ("Types", InterestTypes(i)),
                ("LoanNumber", i.ScheduledItemNumbers)))
            .ToList();

        AddAuto(data, quote, lines);

        return data;
    }

    /// <summary>
    /// GL class rows for proposals. Proposals go to agents, who must not see the schedule
    /// credit/debit, so the schedule modifier is folded into each row's rate and premiums
    /// (net figures) and the rows add up to the modified premium. GL.ScheduleModifier stays
    /// available for internal documents only.
    /// </summary>
    private static void AddClassificationDetail(
        DocumentMergeData data,
        Submission submission,
        IReadOnlyList<QuoteRatingLine> lines,
        QuoteRatingSnapshot? snapshot)
    {
        var locations = submission.Locations.Where(l => !l.IsDeleted).ToList();
        var modifier = snapshot is { ScheduleModifier: > 0m } ? snapshot.ScheduleModifier : 1.0m;

        var raw = submission.GLClassifications
            .Where(c => !c.IsDeleted)
            .OrderBy(c => c.LocationNumber)
            .ThenBy(c => c.ClassCode)
            .Select(c =>
            {
                var line = lines.FirstOrDefault(l => l.ExposureRef == $"GL-{c.LocationNumber:D3}-{c.ClassCode}");
                return (Class: c, Line: line, Detail: ReadGlLineDetail(line));
            })
            .ToList();

        // Net premiums per row, rounded to whole dollars, then the rounding difference is put on
        // the largest row so the table total equals the (rounded) modified premium.
        var net = raw.Select(r => (
                PremOps: r.Detail.PremOps.HasValue ? Math.Round(r.Detail.PremOps.Value * modifier, 0, MidpointRounding.AwayFromZero) : (decimal?)null,
                Products: r.Detail.Products.HasValue ? Math.Round(r.Detail.Products.Value * modifier, 0, MidpointRounding.AwayFromZero) : (decimal?)null))
            .ToList();
        var unroundedTotal = raw.Sum(r => (r.Detail.PremOps ?? 0m) + (r.Detail.Products ?? 0m));
        var target = Math.Round(unroundedTotal * modifier, 0, MidpointRounding.AwayFromZero);
        var diff = target - net.Sum(n => (n.PremOps ?? 0m) + (n.Products ?? 0m));
        if (diff != 0m && net.Count > 0)
        {
            var largest = net
                .Select((n, i) => (Index: i, Amount: n.PremOps ?? 0m))
                .OrderByDescending(x => x.Amount)
                .First().Index;
            net[largest] = (net[largest].PremOps.HasValue ? net[largest].PremOps + diff : net[largest].PremOps,
                net[largest].PremOps.HasValue ? net[largest].Products : (net[largest].Products ?? 0m) + diff);
        }

        var rows = raw.Select((r, i) =>
            {
                var c = r.Class;
                var location = locations.FirstOrDefault(l => l.LocationNumber == c.LocationNumber);
                var locationText = location == null
                    ? $"Location {c.LocationNumber}"
                    : JoinNonEmpty(", ", location.Address, JoinCityStateZip(location.City, location.State, null));
                var rowPremium = net[i].PremOps.HasValue || net[i].Products.HasValue
                    ? (net[i].PremOps ?? 0m) + (net[i].Products ?? 0m)
                    : r.Line == null ? (decimal?)null : Math.Round(r.Line.LinePremium * modifier, 0, MidpointRounding.AwayFromZero);

                return Row(
                    ("LocationNumber", c.LocationNumber),
                    ("Location", locationText),
                    ("ClassCode", c.ClassCode),
                    ("ClassDescription", c.Description),
                    ("PremiumBasis", c.PremiumBasis),
                    ("Exposure", c.Exposure),
                    // Net rate: the row's premium per exposure unit, so rate × exposure ties to the premium shown.
                    ("Rate", r.Detail.Units is > 0m && rowPremium.HasValue
                        ? Math.Round(rowPremium.Value / r.Detail.Units.Value, 3)
                        : r.Detail.Rate.HasValue ? r.Detail.Rate.Value * modifier : null),
                    ("ExposureUnits", r.Detail.Units),
                    ("PremOpsPremium", net[i].PremOps),
                    ("ProductsPremium", net[i].Products),
                    ("Premium", rowPremium));
            })
            .ToList();

        data.RepeatingValues[GeneralLiabilityMergeData.ClassificationsBlock] = rows;
        data.Values["GLClassifications.Count"] = rows.Count;
        data.Values["GL.PremOpsTotal"] = rows.Count == 0 ? null : net.Sum(n => n.PremOps ?? 0m);
        data.Values["GL.ProductsTotal"] = rows.Count == 0 ? null : net.Sum(n => n.Products ?? 0m);
        data.Values["GL.ClassPremiumTotal"] = rows.Count == 0 ? null : rows.Sum(r => (decimal?)r["Premium"] ?? 0m);
        data.Values["GL.ScheduleModifier"] = snapshot?.ScheduleModifier;
    }

    /// <summary>
    /// Whole-dollar class rows can drift a dollar or two from the rated GL premium. Put the
    /// difference on the largest row so the class table adds up to the premium shown.
    /// </summary>
    private static void ReconcileClassTotals(DocumentMergeData data, decimal basePremium)
    {
        if (!data.RepeatingValues.TryGetValue(GeneralLiabilityMergeData.ClassificationsBlock, out var rows) || rows.Count == 0)
            return;
        if (data.Values.GetValueOrDefault("GL.PremOpsTotal") is not decimal premOps)
            return;
        var products = data.Values.GetValueOrDefault("GL.ProductsTotal") as decimal? ?? 0m;
        var diff = basePremium - (premOps + products);
        if (diff == 0m || Math.Abs(diff) > Math.Max(5m, rows.Count))
            return;

        var largest = rows
            .Where(r => r is Dictionary<string, object?> && r.GetValueOrDefault("PremOpsPremium") is decimal)
            .OrderByDescending(r => (decimal)r["PremOpsPremium"]!)
            .FirstOrDefault() as Dictionary<string, object?>;
        if (largest == null)
            return;

        largest["PremOpsPremium"] = (decimal)largest["PremOpsPremium"]! + diff;
        var rowPremium = (largest.GetValueOrDefault("Premium") as decimal? ?? 0m) + diff;
        largest["Premium"] = rowPremium;
        if (largest.GetValueOrDefault("ExposureUnits") is decimal units && units > 0m)
            largest["Rate"] = Math.Round(rowPremium / units, 3);

        data.Values["GL.PremOpsTotal"] = premOps + diff;
        if (data.Values.GetValueOrDefault("GL.ClassPremiumTotal") is decimal classTotal)
            data.Values["GL.ClassPremiumTotal"] = classTotal + diff;
    }

    private static (decimal? Rate, decimal? PremOps, decimal? Products, decimal? Units) ReadGlLineDetail(QuoteRatingLine? line)
    {
        if (line == null)
            return (null, null, null, null);

        decimal? rate = null, basePo = null, basePco = null, ilfPo = null, ilfPco = null;
        try
        {
            using var inputs = JsonDocument.Parse(line.Inputs);
            basePo = ReadDecimal(inputs.RootElement, "base_po");
            basePco = ReadDecimal(inputs.RootElement, "base_pco");
            using var factors = JsonDocument.Parse(line.FactorsApplied);
            rate = ReadDecimal(factors.RootElement, "co_rate_334");
            ilfPo = ReadDecimal(factors.RootElement, "ilf_po");
            ilfPco = ReadDecimal(factors.RootElement, "ilf_pco");
        }
        catch (JsonException)
        {
            // Older snapshots: only the line total is known.
        }

        decimal? premOps = basePo.HasValue && ilfPo.HasValue ? Math.Round(basePo.Value * ilfPo.Value, 0) : null;
        decimal? products = basePco.HasValue && ilfPco.HasValue ? Math.Round(basePco.Value * ilfPco.Value, 0) : null;
        if (premOps == null && products == null)
            premOps = line.LinePremium;
        // Exposure units (exposure ÷ rating divisor) = base P/O premium ÷ P/O rate.
        decimal? units = rate is > 0m && basePo is > 0m ? basePo / rate : null;
        return (rate, premOps, products, units);
    }

    private static decimal? ReadDecimal(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object
           && root.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetDecimal(out var result)
            ? result
            : null;

    private static void AddInlandMarine(DocumentMergeData data, Quote quote, QuoteRatingSnapshot? snapshot, IReadOnlyList<QuoteRatingLine> lines)
    {
        // Fixed IM optional endorsements: status + premium per endorsement, so a template can
        // list all of them (with its own limit wording) as Included / Excluded.
        var imEndorsements = new (string Tag, string Code, bool? Selected)[]
        {
            ("IM.DebrisRemoval", "DEBRIS", snapshot?.DebrisRemoval),
            ("IM.RentalReimbursement", "RENTAL", snapshot?.RentalReimbursement),
            ("IM.TowingStorageRecovery", "TOWING", snapshot?.TowingStorageRecovery),
            ("IM.NewlyAcquiredEquipment", "NEWLY", snapshot?.NewlyAcquiredEquipment),
        };
        foreach (var (tag, code, selected) in imEndorsements)
        {
            var line = lines.FirstOrDefault(l => l.ExposureRef == $"IM-END-{code}");
            data.Values[tag] = selected == null ? null : selected.Value ? "Included" : "Excluded";
            data.Values[$"{tag}Premium"] = line?.LinePremium;
        }

        var submission = quote.Submission;
        var im = submission.IMCoverages;
        var equipment = submission.Equipment.Where(e => !e.IsDeleted).OrderBy(e => e.ItemNumber).ToList();
        var coinsurance = im?.CoinsurancePercentage;

        var premiumByItem = new Dictionary<int, decimal>();
        foreach (var line in lines.Where(l => l.ExposureRef.StartsWith("EQ-", StringComparison.OrdinalIgnoreCase)))
        {
            var digits = new string(line.ExposureRef.Skip(3).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var item))
                premiumByItem[item] = premiumByItem.GetValueOrDefault(item) + line.LinePremium;
        }

        var tiv = equipment.Sum(e => e.Value ?? 0m);
        data.Values["IM.ScheduledEquipmentTotal"] = im?.ScheduledEquipmentTotalLimit ?? (equipment.Count == 0 ? null : tiv);
        data.Values["IM.UnscheduledEquipmentLimit"] = im?.UnscheduledEquipmentLimit;
        data.Values["IM.MaximumValueAnyOneItem"] = im?.MaximumValueAnyOneItem
            ?? (equipment.Count == 0 ? null : equipment.Max(e => e.Value ?? 0m));
        data.Values["IM.Deductible"] = im?.Deductible;
        data.Values["IM.CoinsurancePercentage"] = coinsurance.HasValue ? $"{coinsurance.Value:0.##}%" : null;
        data.Values["IM.EquipmentCount"] = equipment.Count;
        data.Values["IM.EquipmentPremiumTotal"] = premiumByItem.Count == 0 ? null : premiumByItem.Values.Sum();

        data.RepeatingValues["Equipment"] = equipment
            .Select(e => Row(
                ("ItemNumber", e.ItemNumber),
                ("Description", e.Description),
                ("Type", e.EquipmentType?.Name ?? e.Description),
                ("Year", e.Year),
                ("Make", e.Make),
                ("Model", e.Model),
                ("SerialNumber", e.SerialNumber),
                ("Value", e.Value),
                ("Limit", e.Value),
                ("Deductible", e.Deductible),
                ("SettlementBasis", string.IsNullOrWhiteSpace(e.SettlementBasis) ? "ACV" : e.SettlementBasis),
                ("Coinsurance", coinsurance.HasValue ? $"{coinsurance.Value:0.##}%" : null),
                ("Premium", premiumByItem.TryGetValue(e.ItemNumber, out var p) ? p : null),
                ("Location", string.Empty),
                ("Territory", e.TerritoryCode)))
            .ToList();

        data.RepeatingValues[LossPayeesBlock] = submission.AdditionalInterests
            .Where(i => !i.IsDeleted && i.LossPayee && i.LineOfBusiness == quote.LineOfBusiness)
            .OrderBy(i => i.Name)
            .Select(i => Row(
                ("Items", string.IsNullOrWhiteSpace(i.ScheduledItemNumbers) ? "All" : i.ScheduledItemNumbers),
                ("Name", i.Name),
                ("Address", JoinNonEmpty(", ", i.AddressLine1, i.AddressLine2)),
                ("City", i.City),
                ("State", i.State),
                ("ZipCode", i.ZipCode),
                ("FullAddress", JoinNonEmpty(", ", i.AddressLine1, i.AddressLine2, JoinCityStateZip(i.City, i.State, i.ZipCode)))))
            .ToList();
        data.Values["LossPayees.Count"] = data.RepeatingValues[LossPayeesBlock].Count;
    }

    private static void AddAuto(DocumentMergeData data, Quote quote, IReadOnlyList<QuoteRatingLine> lines)
    {
        var submission = quote.Submission;
        var vehicles = submission.Vehicles.Where(v => !v.IsDeleted).OrderBy(v => v.UnitNumber).ToList();
        var premiumByUnit = new Dictionary<int, decimal>();
        foreach (var line in lines.Where(l => l.ExposureRef.StartsWith("VEH-", StringComparison.OrdinalIgnoreCase)))
        {
            var digits = new string(line.ExposureRef.Skip(4).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var unit))
                premiumByUnit[unit] = premiumByUnit.GetValueOrDefault(unit) + line.LinePremium;
        }

        data.RepeatingValues["Vehicles"] = vehicles
            .Select(v => Row(
                ("UnitNumber", v.UnitNumber),
                ("Year", v.Year),
                ("Make", v.Make),
                ("Model", v.Model),
                ("Type", v.VehicleClass == VehicleClass.Unknown ? null : v.VehicleClass.ToString()),
                ("Vin", v.Vin),
                ("StatedValue", v.ApdStatedValue),
                ("CompDeductible", v.ApdCompDeductible),
                ("CollDeductible", v.ApdCollDeductible),
                ("Premium", premiumByUnit.TryGetValue(v.UnitNumber, out var p) ? p : null)))
            .ToList();

        var values = vehicles.Where(v => v.ApdStatedValue.HasValue).Select(v => v.ApdStatedValue!.Value).ToList();
        data.Values["Vehicles.Count"] = vehicles.Count;
        data.Values["Vehicles.PowerUnits"] = vehicles.Count(v => v.VehicleClass != VehicleClass.Trailer);
        data.Values["Vehicles.Trailers"] = vehicles.Count(v => v.VehicleClass == VehicleClass.Trailer);
        data.Values["APD.TotalStatedValue"] = values.Count == 0 ? null : values.Sum();
        data.Values["APD.MaxStatedValue"] = values.Count == 0 ? null : values.Max();
        data.Values["Auto.VehiclePremiumTotal"] = premiumByUnit.Count == 0 ? null : premiumByUnit.Values.Sum();

        var drivers = submission.Drivers.Where(d => !d.IsDeleted).OrderBy(d => d.DriverNumber).ToList();
        data.RepeatingValues["Drivers"] = drivers
            .Select(d => Row(
                ("DriverNumber", d.DriverNumber),
                ("Name", d.Name),
                ("LicenseState", d.LicenseState),
                ("DateHired", d.DateHired),
                ("DateOfBirth", d.DateOfBirth)))
            .ToList();
        data.Values["Drivers.Count"] = drivers.Count;
    }

    private static bool IsEndorsementLine(QuoteRatingLine line)
        => line.ExposureRef.StartsWith("GL-END-", StringComparison.Ordinal)
           || line.ExposureRef.StartsWith("IM-END-", StringComparison.Ordinal)
           || line.ExposureRef.StartsWith("ADDINT-", StringComparison.Ordinal)
           || line.ExposureRef == "GL-TRIA";

    private static string EndorsementName(QuoteRatingLine line)
    {
        if (line.ExposureRef == "GL-TRIA")
            return "Terrorism (TRIA)";

        var inputs = ReadInputs(line);
        var name = string.IsNullOrWhiteSpace(inputs.Type) ? line.ExposureRef : inputs.Type!;
        return inputs.Blanket ? $"Blanket {name}" : name;
    }

    private static string? EndorsementDetail(QuoteRatingLine line, Submission submission)
    {
        if (line.ExposureRef == "GL-TRIA")
            return "Certified acts of terrorism";
        if (line.ExposureRef == "GL-END-LL")
            return submission.GLCoverages?.LoggingLumberingLimit is > 0 and var limit
                ? limit.ToString("C0", CultureInfo.GetCultureInfo("en-US"))
                : null;
        if (line.ExposureRef.StartsWith("ADDINT-", StringComparison.Ordinal))
        {
            var inputs = ReadInputs(line);
            if (inputs.Blanket)
                return "Blanket, where required by written contract";
            return inputs.Count is > 0 ? $"{inputs.Count} scheduled" : null;
        }
        return null;
    }

    private static (string? Type, bool Blanket, int? Count) ReadInputs(QuoteRatingLine line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line.Inputs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, false, null);
            var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            var blanket = root.TryGetProperty("blanket", out var b) && b.ValueKind == JsonValueKind.True;
            int? count = root.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n) ? n : null;
            return (type, blanket, count);
        }
        catch (JsonException)
        {
            return (null, false, null);
        }
    }

    private static string InterestTypes(SubmissionAdditionalInterest interest)
    {
        var types = new List<string>();
        if (interest.AdditionalInsured) types.Add("Additional Insured");
        if (interest.LossPayee) types.Add("Loss Payee");
        if (interest.WaiverOfSubrogation) types.Add("Waiver of Subrogation");
        if (interest.PrimaryNonContributory) types.Add("Primary & Non-Contributory");
        if (interest.NamedInsured) types.Add("Named Insured");
        return string.Join(", ", types);
    }

    public const string ClaimsFallbackName = "To be confirmed at binding";
    public const string ClaimsFallbackContact = "Provided with policy";

    /// <summary>
    /// Claims.* fields from the claims handler (TPA) assigned to the quote's program / carrier /
    /// line. The *Display fields fall back to neutral wording when no handler or detail is set,
    /// so a template never prints an empty claims box.
    /// </summary>
    public static void AddClaimsHandler(DocumentMergeData data, ClaimsHandler? handler)
    {
        var d = data.Values;
        string Text(string? value) => value?.Trim() ?? string.Empty;
        string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        var cityStateZip = handler is null ? string.Empty : JoinCityStateZip(handler.City, handler.State, handler.ZipCode) ?? string.Empty;
        var street = handler is null
            ? null
            : Blank(string.Join(", ", new[] { handler.AddressLine1, handler.AddressLine2 }.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())));

        d["Claims.HandlerName"] = handler?.Name ?? ClaimsFallbackName;
        d["Claims.ContactName"] = Text(handler?.ContactName);
        d["Claims.Phone"] = Text(handler?.Phone);
        d["Claims.TollFreePhone"] = Text(handler?.TollFreePhone);
        d["Claims.Fax"] = Text(handler?.Fax);
        d["Claims.Email"] = Text(handler?.Email);
        d["Claims.Website"] = Text(handler?.Website);
        d["Claims.AddressLine1"] = Text(handler?.AddressLine1);
        d["Claims.AddressLine2"] = Text(handler?.AddressLine2);
        d["Claims.City"] = Text(handler?.City);
        d["Claims.State"] = Text(handler?.State);
        d["Claims.ZipCode"] = Text(handler?.ZipCode);
        d["Claims.CityStateZip"] = cityStateZip;
        d["Claims.ReportingInstructions"] = Text(handler?.ReportingInstructions);
        d["Claims.PhoneDisplay"] = Blank(handler?.Phone) ?? Blank(handler?.TollFreePhone) ?? ClaimsFallbackContact;
        d["Claims.EmailDisplay"] = Blank(handler?.Email) ?? ClaimsFallbackContact;
        if (street is null && cityStateZip.Length == 0)
        {
            d["Claims.AddressDisplay1"] = "Reporting details are issued";
            d["Claims.AddressDisplay2"] = "with the policy documents";
        }
        else
        {
            d["Claims.AddressDisplay1"] = street ?? cityStateZip;
            d["Claims.AddressDisplay2"] = street is null ? string.Empty : cityStateZip;
        }
    }

    public static string LineOfBusinessLabel(PolicyLineOfBusiness lob) => lob switch
    {
        PolicyLineOfBusiness.GeneralLiability => "General Liability",
        PolicyLineOfBusiness.InlandMarine => "Inland Marine",
        PolicyLineOfBusiness.AutoLiability => "Auto Liability",
        PolicyLineOfBusiness.AutoPhysicalDamage => "Auto Physical Damage",
        _ => System.Text.RegularExpressions.Regex.Replace(lob.ToString(), "(?<=[a-z])(?=[A-Z])", " "),
    };

    private static string? JoinCityStateZip(string? city, string? state, string? zip)
    {
        var stateZip = JoinNonEmpty(" ", state, zip);
        var joined = JoinNonEmpty(", ", city, stateZip);
        return joined.Length == 0 ? null : joined;
    }

    private static string JoinNonEmpty(string separator, params string?[] parts)
        => string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] cells)
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in cells)
            row[key] = value;
        return row;
    }
}
