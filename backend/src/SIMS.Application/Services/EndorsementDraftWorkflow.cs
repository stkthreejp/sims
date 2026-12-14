using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Policies;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

/// <summary>
/// Endorsement drafts: a working copy of the policy's current state (cloned submission + quote)
/// that staff edit with the normal submission and rater screens. The draft is compared with the
/// policy as it stands, priced pro-rata on the change in annual premium, and on issue its state
/// replaces the policy's live submission data.
/// </summary>
internal sealed class EndorsementDraftWorkflow
{
    private static readonly string[] MetaProperties =
        ["Id", "SubmissionId", "QuoteId", "CreatedAt", "UpdatedAt", "IsDeleted", "DeletedAt"];

    private readonly DbContext _db;

    public EndorsementDraftWorkflow(DbContext db)
    {
        _db = db;
    }

    // ── Draft creation ──────────────────────────────────────────────────────

    public async Task<(Submission Submission, Quote Quote)> CreateDraftCopyAsync(Policy policy, int endorsementSequence, Guid userId)
    {
        var sourceSubmission = await _db.Set<Submission>().FirstAsync(s => s.Id == policy.SubmissionId);
        var sourceQuote = await _db.Set<Quote>().FirstAsync(q => q.Id == policy.BoundQuoteId);
        var suffix = $"-E{endorsementSequence:00}";

        var draftSubmission = CloneScalars(sourceSubmission);
        draftSubmission.Id = Guid.NewGuid();
        draftSubmission.SubmissionNumber = await UniqueSubmissionNumberAsync(sourceSubmission.SubmissionNumber + suffix);
        draftSubmission.Status = SubmissionStatus.InProgress;
        draftSubmission.EndorsingPolicyId = policy.Id;
        draftSubmission.RenewingPolicyId = null;
        draftSubmission.CreatedById = userId;
        draftSubmission.CreatedAt = DateTime.UtcNow;
        draftSubmission.UpdatedAt = DateTime.UtcNow;
        _db.Set<Submission>().Add(draftSubmission);

        await CloneChildrenAsync<SubmissionLocation>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionGLClassification>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionAdditionalInterest>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionAdditionalInterestBlanket>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionVehicle>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionDriver>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionEquipment>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionPriorCarrier>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionGLCoverages>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionIMCoverages>(sourceSubmission.Id, draftSubmission.Id);
        await CloneChildrenAsync<SubmissionSupplemental>(sourceSubmission.Id, draftSubmission.Id);

        var draftQuote = CloneScalars(sourceQuote);
        draftQuote.Id = Guid.NewGuid();
        draftQuote.SubmissionId = draftSubmission.Id;
        draftQuote.QuoteNumber = await UniqueQuoteNumberAsync(sourceQuote.QuoteNumber + suffix);
        draftQuote.Status = QuoteStatus.Draft;
        draftQuote.PolicyNumber = null;
        draftQuote.BoundDate = null;
        draftQuote.IssuedDate = null;
        draftQuote.CancelledDate = null;
        // Rate the draft for the full policy term; the endorsement charge is pro-rated from the annual change.
        draftQuote.EffectiveDate = policy.EffectiveDate;
        draftQuote.ExpirationDate = policy.ExpirationDate;
        draftQuote.CreatedById = userId;
        draftQuote.CreatedAt = DateTime.UtcNow;
        draftQuote.UpdatedAt = DateTime.UtcNow;
        // Start the draft at the policy's current annual premium, not the original bound quote's,
        // so an unrated draft on an already-endorsed policy doesn't show a phantom return premium.
        var latestVersion = await _db.Set<PolicyVersion>().AsNoTracking()
            .Where(v => v.PolicyId == policy.Id)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();
        var currentAnnual = await GetCurrentAnnualPremiumAsync(policy, latestVersion);
        if (currentAnnual != draftQuote.PremiumAmount)
        {
            draftQuote.TotalPremium += currentAnnual - draftQuote.PremiumAmount;
            draftQuote.PremiumAmount = currentAnnual;
        }
        _db.Set<Quote>().Add(draftQuote);

        var forms = await _db.Set<QuotePolicyFormSelection>()
            .Where(f => f.QuoteId == sourceQuote.Id && !f.IsDeleted)
            .ToListAsync();
        foreach (var form in forms)
        {
            var clone = CloneScalars(form);
            clone.Id = Guid.NewGuid();
            clone.QuoteId = draftQuote.Id;
            clone.CreatedAt = DateTime.UtcNow;
            clone.UpdatedAt = DateTime.UtcNow;
            _db.Set<QuotePolicyFormSelection>().Add(clone);
        }

        await _db.SaveChangesAsync();
        return (draftSubmission, draftQuote);
    }

    private async Task CloneChildrenAsync<T>(Guid sourceSubmissionId, Guid draftSubmissionId) where T : BaseEntity
    {
        var rows = await _db.Set<T>()
            .Where(e => EF.Property<Guid>(e, "SubmissionId") == sourceSubmissionId && !e.IsDeleted)
            .ToListAsync();
        foreach (var row in rows)
        {
            var clone = CloneScalars(row);
            clone.Id = Guid.NewGuid();
            _db.Entry(clone).Property("SubmissionId").CurrentValue = draftSubmissionId;
            clone.CreatedAt = DateTime.UtcNow;
            clone.UpdatedAt = DateTime.UtcNow;
            _db.Set<T>().Add(clone);
        }
    }

    private T CloneScalars<T>(T source) where T : class
        => (T)_db.Entry(source).CurrentValues.Clone().ToObject();

    private async Task<string> UniqueSubmissionNumberAsync(string candidate)
    {
        var number = candidate;
        for (var i = 2; await _db.Set<Submission>().AnyAsync(s => s.SubmissionNumber == number); i++)
            number = $"{candidate}-{i}";
        return number;
    }

    private async Task<string> UniqueQuoteNumberAsync(string candidate)
    {
        var number = candidate;
        for (var i = 2; await _db.Set<Quote>().AnyAsync(q => q.QuoteNumber == number); i++)
            number = $"{candidate}-{i}";
        return number;
    }

    // ── Preview: diff + pro-rata premium ────────────────────────────────────

    public async Task<EndorsementPreviewDto> BuildPreviewAsync(Policy policy, PolicyTransaction txn)
    {
        var draftQuote = await _db.Set<Quote>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == txn.EndorsementQuoteId);
        var warnings = new List<string>();

        var priorVersion = txn.ResultingPolicyVersionId.HasValue
            ? await _db.Set<PolicyVersion>().AsNoTracking().FirstOrDefaultAsync(v => v.Id == txn.PriorPolicyVersionId)
            : await _db.Set<PolicyVersion>().AsNoTracking()
                .Where(v => v.PolicyId == policy.Id)
                .OrderByDescending(v => v.VersionNumber)
                .FirstOrDefaultAsync();

        var currentAnnual = await GetCurrentAnnualPremiumAsync(policy, priorVersion);

        QuoteRatingSnapshot? draftSnapshot = null;
        if (draftQuote != null)
        {
            draftSnapshot = await _db.Set<QuoteRatingSnapshot>().AsNoTracking()
                .Where(s => s.QuoteId == draftQuote.Id && !s.IsDeleted)
                .OrderByDescending(s => s.RatedAt)
                .FirstOrDefaultAsync();
        }

        var newAnnual = draftSnapshot?.GrandTotalPremium ?? draftQuote?.PremiumAmount ?? currentAnnual;
        var isIssued = txn.ResultingPolicyVersionId.HasValue;
        var changes = isIssued || draftQuote == null
            ? DeserializeChanges(txn.EndorsementChangesJson)
            : await BuildChangesAsync(policy, draftQuote);

        var rerateRequired = false;
        if (draftQuote != null && !isIssued)
        {
            var lastEdit = await GetLastDraftEditAsync(draftQuote);
            var ratingPlanExists = draftSnapshot != null || await HasRatingHistoryAsync(policy.BoundQuoteId);
            if (ratingPlanExists && (draftSnapshot == null || lastEdit > draftSnapshot.RatedAt))
            {
                rerateRequired = changes.Count > 0;
                if (rerateRequired)
                    warnings.Add(draftSnapshot == null
                        ? "The draft has changes but has not been re-rated. Open the draft quote and run the rater."
                        : "The draft changed after it was last rated. Re-rate the draft quote before issuing.");
            }
        }

        var termDays = Math.Max(1, policy.ExpirationDate.DayNumber - policy.EffectiveDate.DayNumber);
        var remainingDays = Math.Clamp(policy.ExpirationDate.DayNumber - txn.EffectiveDate.DayNumber, 0, termDays);
        var factor = Math.Round((decimal)remainingDays / termDays, 6);
        var annualChange = newAnnual - currentAnnual;
        var calculated = Math.Round(annualChange * factor, 0, MidpointRounding.AwayFromZero);

        if (isIssued)
            calculated = txn.PremiumChange;
        if (changes.Count == 0 && draftQuote != null && !isIssued)
            warnings.Add("No changes found between the draft and the current policy yet.");
        if (calculated < 0 && !isIssued)
            warnings.Add("This endorsement returns premium. Return-premium endorsements cannot be issued until return-premium accounting is configured.");

        return new EndorsementPreviewDto
        {
            TransactionId = txn.Id,
            TransactionNumber = txn.TransactionNumber,
            Status = txn.Status,
            DraftQuoteId = draftQuote?.Id ?? txn.EndorsementQuoteId,
            DraftQuoteNumber = draftQuote?.QuoteNumber,
            DraftSubmissionId = draftQuote?.SubmissionId,
            PriorVersionNumber = priorVersion?.VersionNumber,
            PolicyEffectiveDate = policy.EffectiveDate,
            PolicyExpirationDate = policy.ExpirationDate,
            EndorsementEffectiveDate = txn.EffectiveDate,
            TermDays = termDays,
            RemainingDays = remainingDays,
            ProRataFactor = factor,
            CurrentAnnualPremium = currentAnnual,
            NewAnnualPremium = newAnnual,
            AnnualPremiumChange = annualChange,
            CalculatedPremiumChange = calculated,
            IsReturnPremium = calculated < 0,
            DraftRated = draftSnapshot != null,
            DraftRatedAt = draftSnapshot?.RatedAt,
            RerateRequired = rerateRequired,
            Changes = changes,
            Warnings = warnings,
        };
    }

    public async Task<Guid?> GetLatestDraftSnapshotIdAsync(Guid draftQuoteId)
        => await _db.Set<QuoteRatingSnapshot>()
            .Where(s => s.QuoteId == draftQuoteId && !s.IsDeleted)
            .OrderByDescending(s => s.RatedAt)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync();

    private async Task<decimal> GetCurrentAnnualPremiumAsync(Policy policy, PolicyVersion? priorVersion)
    {
        if (priorVersion?.AnnualPremium is decimal annual)
            return annual;
        if (priorVersion?.RatingSnapshotId is Guid snapshotId)
        {
            var total = await _db.Set<QuoteRatingSnapshot>().AsNoTracking()
                .Where(s => s.Id == snapshotId)
                .Select(s => (decimal?)s.GrandTotalPremium)
                .FirstOrDefaultAsync();
            if (total.HasValue)
                return total.Value;
        }
        var boundQuotePremium = await _db.Set<Quote>().AsNoTracking()
            .Where(q => q.Id == policy.BoundQuoteId)
            .Select(q => (decimal?)q.PremiumAmount)
            .FirstOrDefaultAsync();
        return boundQuotePremium ?? policy.PremiumAmount;
    }

    private Task<bool> HasRatingHistoryAsync(Guid boundQuoteId)
        => _db.Set<QuoteRatingSnapshot>().AnyAsync(s => s.QuoteId == boundQuoteId && !s.IsDeleted);

    private async Task<DateTime> GetLastDraftEditAsync(Quote draftQuote)
    {
        var submissionId = draftQuote.SubmissionId;
        // The draft quote itself is left out: the rater stamps quote.UpdatedAt just after the
        // snapshot's RatedAt, so including it would always demand another re-rate.
        var stamps = new List<DateTime>
        {
            await MaxUpdatedAsync<SubmissionLocation>(submissionId),
            await MaxUpdatedAsync<SubmissionGLClassification>(submissionId),
            await MaxUpdatedAsync<SubmissionAdditionalInterest>(submissionId),
            await MaxUpdatedAsync<SubmissionAdditionalInterestBlanket>(submissionId),
            await MaxUpdatedAsync<SubmissionVehicle>(submissionId),
            await MaxUpdatedAsync<SubmissionDriver>(submissionId),
            await MaxUpdatedAsync<SubmissionEquipment>(submissionId),
            await MaxUpdatedAsync<SubmissionGLCoverages>(submissionId),
            await MaxUpdatedAsync<SubmissionIMCoverages>(submissionId),
        };
        return stamps.Max();
    }

    private async Task<DateTime> MaxUpdatedAsync<T>(Guid submissionId) where T : BaseEntity
        => await _db.Set<T>()
            .IgnoreQueryFilters()
            .Where(e => EF.Property<Guid>(e, "SubmissionId") == submissionId)
            .Select(e => (DateTime?)e.UpdatedAt)
            .MaxAsync() ?? DateTime.MinValue;

    // ── Diff ────────────────────────────────────────────────────────────────

    private async Task<List<EndorsementChangeDto>> BuildChangesAsync(Policy policy, Quote draftQuote)
    {
        var current = policy.SubmissionId;
        var draft = draftQuote.SubmissionId;
        var changes = new List<EndorsementChangeDto>();

        changes.AddRange(await DiffCollectionAsync<SubmissionLocation>(current, draft, "Location",
            l => $"Location {l.LocationNumber}", DescribeLocation));
        changes.AddRange(await DiffCollectionAsync<SubmissionGLClassification>(current, draft, "GL classification",
            c => $"Loc {c.LocationNumber} · {c.ClassCode ?? "(no code)"}", DescribeClassification));
        changes.AddRange(await DiffCollectionAsync<SubmissionAdditionalInterest>(current, draft, "Additional interest",
            i => $"{i.Name.Trim()} ({Humanize(i.LineOfBusiness.ToString())})", DescribeInterest));
        changes.AddRange(await DiffCollectionAsync<SubmissionAdditionalInterestBlanket>(current, draft, "Blanket additional interest",
            b => Humanize(b.LineOfBusiness.ToString()), DescribeBlanket));
        changes.AddRange(await DiffCollectionAsync<SubmissionVehicle>(current, draft, "Vehicle",
            v => string.IsNullOrWhiteSpace(v.Vin) ? $"Unit {v.UnitNumber}" : $"VIN {v.Vin}",
            DescribeVehicle));
        changes.AddRange(await DiffCollectionAsync<SubmissionDriver>(current, draft, "Driver",
            d => string.IsNullOrWhiteSpace(d.LicenseNumber) ? d.Name : $"{d.Name} ({d.LicenseNumber})",
            d => JoinParts(d.Name, string.IsNullOrWhiteSpace(d.LicenseNumber) ? null : $"license {d.LicenseNumber} {d.LicenseState}".Trim())));
        changes.AddRange(await DiffCollectionAsync<SubmissionEquipment>(current, draft, "Equipment",
            e => string.IsNullOrWhiteSpace(e.SerialNumber) ? $"Item {e.ItemNumber}" : $"Serial {e.SerialNumber}",
            DescribeEquipment));
        changes.AddRange(await DiffCollectionAsync<SubmissionGLCoverages>(current, draft, "GL limits & options", _ => "General liability"));
        changes.AddRange(await DiffCollectionAsync<SubmissionIMCoverages>(current, draft, "IM coverage", _ => "Inland marine"));

        var boundQuote = await _db.Set<Quote>().AsNoTracking().FirstAsync(q => q.Id == policy.BoundQuoteId);
        var quoteFields = DiffFields(QuoteCoverageValues(boundQuote), QuoteCoverageValues(draftQuote));
        if (quoteFields.Count > 0)
            changes.Add(new EndorsementChangeDto { Category = "Policy coverage", Item = "Quote", ChangeType = "Changed", Fields = quoteFields });

        changes.AddRange(await DiffFormsAsync(policy.BoundQuoteId, draftQuote.Id));
        return changes;
    }

    private static Dictionary<string, string?> QuoteCoverageValues(Quote q) => new()
    {
        ["Coverage description"] = q.CoverageDescription,
        ["Limit"] = FormatValue(q.Limit),
        ["Deductible"] = FormatValue(q.Deductible),
        ["UM limit"] = FormatValue(q.UninsuredMotoristLimit),
        ["Med pay limit"] = FormatValue(q.MedicalPaymentsLimit),
    };

    private async Task<List<EndorsementChangeDto>> DiffFormsAsync(Guid currentQuoteId, Guid draftQuoteId)
    {
        async Task<Dictionary<Guid, string>> Load(Guid quoteId) => await _db.Set<QuotePolicyFormSelection>().AsNoTracking()
            .Where(f => f.QuoteId == quoteId && f.IsIncluded && !f.IsDeleted)
            .Select(f => new { f.PolicyFormTemplateId, f.PolicyFormTemplate.FormNumber, f.PolicyFormTemplate.Name })
            .ToDictionaryAsync(f => f.PolicyFormTemplateId, f => $"{f.FormNumber} {f.Name}".Trim());

        var before = await Load(currentQuoteId);
        var after = await Load(draftQuoteId);
        var changes = new List<EndorsementChangeDto>();
        foreach (var added in after.Where(a => !before.ContainsKey(a.Key)))
            changes.Add(new EndorsementChangeDto { Category = "Form", Item = added.Value, ChangeType = "Added" });
        foreach (var removed in before.Where(b => !after.ContainsKey(b.Key)))
            changes.Add(new EndorsementChangeDto { Category = "Form", Item = removed.Value, ChangeType = "Removed" });
        return changes;
    }

    // ── Plain-language descriptions for added / removed rows (used on customer documents) ──

    private static string? JoinParts(params string?[] parts)
        => string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    private static string? FormatAddress(string? line1, string? line2, string? city, string? state, string? zip)
        => JoinParts(line1, line2, city, $"{state} {zip}".Trim());

    private static string DescribeLocation(SubmissionLocation l)
        => JoinParts(FormatAddress(l.Address, null, l.City, l.State, l.ZipCode), l.County == null ? null : $"{l.County} County") ?? "";

    private static string DescribeClassification(SubmissionGLClassification c)
        => JoinParts(
            $"Class {c.ClassCode} {c.Description}".Trim(),
            c.Exposure is decimal e ? $"{c.PremiumBasis} {e.ToString("N0", CultureInfo.GetCultureInfo("en-US"))}".Trim() : c.PremiumBasis) ?? "";

    private static string DescribeInterest(SubmissionAdditionalInterest i)
    {
        var roles = new List<string>();
        if (i.AdditionalInsured) roles.Add("Additional Insured");
        if (i.WaiverOfSubrogation) roles.Add("Waiver of Subrogation");
        if (i.PrimaryNonContributory) roles.Add("Primary and Non-Contributory");
        if (i.LossPayee) roles.Add("Loss Payee");
        if (i.NamedInsured) roles.Add("Named Insured");
        var appliesTo = i.AppliesToType == AdditionalInterestAppliesToType.ScheduledItems && !string.IsNullOrWhiteSpace(i.ScheduledItemNumbers)
            ? $"scheduled items {i.ScheduledItemNumbers}"
            : null;
        return JoinParts(
            roles.Count > 0 ? string.Join(" / ", roles) : null,
            appliesTo,
            FormatAddress(i.AddressLine1, i.AddressLine2, i.City, i.State, i.ZipCode)) ?? "";
    }

    private static string DescribeBlanket(SubmissionAdditionalInterestBlanket b)
    {
        var roles = new List<string>();
        if (b.AdditionalInsured) roles.Add("Blanket Additional Insured");
        if (b.WaiverOfSubrogation) roles.Add("Blanket Waiver of Subrogation");
        if (b.PrimaryNonContributory) roles.Add("Blanket Primary and Non-Contributory");
        return string.Join(" / ", roles);
    }

    private async Task<List<EndorsementChangeDto>> DiffCollectionAsync<T>(
        Guid currentSubmissionId, Guid draftSubmissionId, string category, Func<T, string> key,
        Func<T, string?>? describe = null) where T : BaseEntity
    {
        List<EndorsementFieldChangeDto> Describe(T row, bool added)
        {
            if (describe != null)
            {
                var text = describe(row);
                return string.IsNullOrWhiteSpace(text)
                    ? []
                    : [added ? new EndorsementFieldChangeDto { Field = "Details", After = text } : new EndorsementFieldChangeDto { Field = "Details", Before = text }];
            }
            return ScalarValues(row).Where(v => !string.IsNullOrEmpty(v.Value) && v.Value != "No")
                .Select(v => added ? new EndorsementFieldChangeDto { Field = v.Key, After = v.Value } : new EndorsementFieldChangeDto { Field = v.Key, Before = v.Value })
                .ToList();
        }

        var before = await LoadRowsAsync<T>(currentSubmissionId);
        var after = await LoadRowsAsync<T>(draftSubmissionId);
        var beforeByKey = KeyRows(before, key);
        var afterByKey = KeyRows(after, key);
        var changes = new List<EndorsementChangeDto>();

        foreach (var (k, row) in afterByKey)
        {
            if (!beforeByKey.TryGetValue(k, out var prior))
            {
                changes.Add(new EndorsementChangeDto
                {
                    Category = category,
                    Item = k,
                    ChangeType = "Added",
                    Fields = Describe(row, added: true),
                });
                continue;
            }
            var fields = DiffFields(ScalarValues(prior), ScalarValues(row));
            if (fields.Count > 0)
                changes.Add(new EndorsementChangeDto { Category = category, Item = k, ChangeType = "Changed", Fields = fields });
        }
        foreach (var (k, row) in beforeByKey.Where(b => !afterByKey.ContainsKey(b.Key)))
        {
            changes.Add(new EndorsementChangeDto
            {
                Category = category,
                Item = k,
                ChangeType = "Removed",
                Fields = Describe(row, added: false),
            });
        }
        return changes;
    }

    private Task<List<T>> LoadRowsAsync<T>(Guid submissionId) where T : BaseEntity
        => _db.Set<T>().AsNoTracking()
            .Where(e => EF.Property<Guid>(e, "SubmissionId") == submissionId && !e.IsDeleted)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync();

    private static Dictionary<string, T> KeyRows<T>(List<T> rows, Func<T, string> key)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var k = key(row);
            var candidate = k;
            for (var i = 2; result.ContainsKey(candidate); i++)
                candidate = $"{k} #{i}";
            result[candidate] = row;
        }
        return result;
    }

    private Dictionary<string, string?> ScalarValues<T>(T row) where T : class
    {
        var entityType = _db.Model.FindEntityType(typeof(T))!;
        var values = new Dictionary<string, string?>();
        foreach (var property in entityType.GetProperties())
        {
            if (MetaProperties.Contains(property.Name) || property.PropertyInfo == null)
                continue;
            values[FieldLabel(property.Name)] = FormatValue(property.PropertyInfo.GetValue(row));
        }
        return values;
    }

    private static List<EndorsementFieldChangeDto> DiffFields(Dictionary<string, string?> before, Dictionary<string, string?> after)
    {
        var fields = new List<EndorsementFieldChangeDto>();
        foreach (var (name, value) in after)
        {
            before.TryGetValue(name, out var prior);
            if (!string.Equals(prior ?? "", value ?? "", StringComparison.Ordinal))
                fields.Add(new EndorsementFieldChangeDto { Field = name, Before = prior, After = value });
        }
        return fields;
    }

    private static string Money(decimal value) => value.ToString("C0", CultureInfo.GetCultureInfo("en-US"));

    private static string? DescribeVehicle(SubmissionVehicle v) => JoinParts(
        $"Unit {v.UnitNumber}",
        $"{v.Year} {v.Make} {v.Model}".Trim(),
        string.IsNullOrWhiteSpace(v.Vin) ? null : $"VIN {v.Vin}",
        v.ApdStatedValue is decimal sv ? $"stated amount {Money(sv)}" : null,
        v.ApdCompDeductible is decimal cd ? $"comprehensive deductible {Money(cd)}" : null,
        v.ApdCollDeductible is decimal kd ? $"collision deductible {Money(kd)}" : null);

    private static string? DescribeEquipment(SubmissionEquipment e) => JoinParts(
        $"Item {e.ItemNumber}",
        $"{e.Year} {e.Make} {e.Model}".Trim(),
        e.Description,
        string.IsNullOrWhiteSpace(e.SerialNumber) ? null : $"serial {e.SerialNumber}",
        e.Value is decimal v ? $"value {Money(v)}" : null,
        e.Deductible is decimal d ? $"deductible {Money(d)}" : null);

    private static readonly Dictionary<string, string> FieldLabels = new()
    {
        ["ApdStatedValue"] = "Stated amount",
        ["ApdCompDeductible"] = "Comprehensive deductible",
        ["ApdCollDeductible"] = "Collision deductible",
        ["ApdState"] = "State",
        ["ApdVehicleClass"] = "APD vehicle class",
        ["ApdRoadType"] = "Road type",
        ["ApdOperationCode"] = "Operation code",
        ["ApdDriverAgeCode"] = "Driver age code",
        ["ApdDriverPointsCode"] = "Driver points code",
        ["ApdDriverExpMod"] = "Driver experience factor",
        ["GaragingZip"] = "Garaging ZIP",
        ["AppliesToType"] = "Applies to",
        ["LineOfBusiness"] = "Line of business",
        ["ScheduledItemNumbers"] = "Scheduled items",
        ["PrimaryNonContributory"] = "Primary and non-contributory",
        ["AiIndividualCount"] = "Additional insured count",
        ["AiBlanket"] = "Blanket additional insured",
        ["WosIndividualCount"] = "Waiver of subrogation count",
        ["WosBlanket"] = "Blanket waiver of subrogation",
        ["IncludeTria"] = "Terrorism (TRIA)",
        ["PersonalAndAdvInjury"] = "Personal and advertising injury",
        ["ProductsCompletedOps"] = "Products-completed operations aggregate",
        ["Vin"] = "VIN",
        ["Gvw"] = "GVW",
    };

    private static string FieldLabel(string propertyName)
    {
        if (FieldLabels.TryGetValue(propertyName, out var label))
            return label;
        var words = Humanize(propertyName);
        return words.Length > 1 ? words[0] + words[1..].ToLowerInvariant() : words;
    }

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        Enum e => Humanize(e.ToString()),
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        bool b => b ? "Yes" : "No",
        DateOnly d => d.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture),
        string s => string.IsNullOrWhiteSpace(s) ? null : s.Trim(),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture),
    };

    private static string Humanize(string name)
    {
        var chars = new List<char>(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1]))))
                chars.Add(' ');
            chars.Add(c);
        }
        return new string(chars.ToArray());
    }

    public static string SerializeChanges(IReadOnlyList<EndorsementChangeDto> changes)
        => JsonSerializer.Serialize(changes);

    private static List<EndorsementChangeDto> DeserializeChanges(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<EndorsementChangeDto>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    // ── Issue: apply the draft to the policy ────────────────────────────────

    public async Task ApplyDraftAsync(Policy policy, Quote draftQuote)
    {
        var liveId = policy.SubmissionId;
        var draftId = draftQuote.SubmissionId;

        await ReplaceCollectionAsync<SubmissionLocation>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionGLClassification>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionAdditionalInterest>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionAdditionalInterestBlanket>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionVehicle>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionDriver>(liveId, draftId);
        await ReplaceCollectionAsync<SubmissionEquipment>(liveId, draftId);
        await ReplaceSingleAsync<SubmissionGLCoverages>(liveId, draftId);
        await ReplaceSingleAsync<SubmissionIMCoverages>(liveId, draftId);
        await ReplaceSingleAsync<SubmissionSupplemental>(liveId, draftId);

        var liveSubmission = await _db.Set<Submission>().FirstAsync(s => s.Id == liveId);
        var draftSubmission = await _db.Set<Submission>().FirstAsync(s => s.Id == draftId);
        liveSubmission.DescriptionOfOperations = draftSubmission.DescriptionOfOperations;
        draftSubmission.Status = SubmissionStatus.Bound;

        var boundQuote = await _db.Set<Quote>().FirstAsync(q => q.Id == policy.BoundQuoteId);
        var trackedDraftQuote = await _db.Set<Quote>().FirstAsync(q => q.Id == draftQuote.Id);
        boundQuote.CoverageDescription = trackedDraftQuote.CoverageDescription;
        boundQuote.Limit = trackedDraftQuote.Limit;
        boundQuote.Deductible = trackedDraftQuote.Deductible;
        boundQuote.UninsuredMotoristLimit = trackedDraftQuote.UninsuredMotoristLimit;
        boundQuote.MedicalPaymentsLimit = trackedDraftQuote.MedicalPaymentsLimit;
        // Lock the draft quote so it can no longer be edited or bound.
        trackedDraftQuote.Status = QuoteStatus.Bound;

        var liveForms = await _db.Set<QuotePolicyFormSelection>()
            .Where(f => f.QuoteId == boundQuote.Id && !f.IsDeleted).ToListAsync();
        var draftForms = await _db.Set<QuotePolicyFormSelection>()
            .Where(f => f.QuoteId == trackedDraftQuote.Id && !f.IsDeleted).ToListAsync();
        foreach (var form in liveForms)
            SoftDelete(form);
        foreach (var form in draftForms)
        {
            var clone = CloneScalars(form);
            clone.Id = Guid.NewGuid();
            clone.QuoteId = boundQuote.Id;
            _db.Set<QuotePolicyFormSelection>().Add(clone);
        }

        await _db.SaveChangesAsync();
    }

    private async Task ReplaceCollectionAsync<T>(Guid liveSubmissionId, Guid draftSubmissionId) where T : BaseEntity
    {
        var live = await _db.Set<T>().Where(e => EF.Property<Guid>(e, "SubmissionId") == liveSubmissionId && !e.IsDeleted).ToListAsync();
        var draft = await _db.Set<T>().Where(e => EF.Property<Guid>(e, "SubmissionId") == draftSubmissionId && !e.IsDeleted).ToListAsync();
        foreach (var row in live)
            SoftDelete(row);
        // Copies (not moves) so the draft submission keeps a full record of what was issued.
        foreach (var row in draft)
        {
            var clone = CloneScalars(row);
            clone.Id = Guid.NewGuid();
            _db.Entry(clone).Property("SubmissionId").CurrentValue = liveSubmissionId;
            _db.Set<T>().Add(clone);
        }
    }

    private async Task ReplaceSingleAsync<T>(Guid liveSubmissionId, Guid draftSubmissionId) where T : BaseEntity
    {
        var live = await _db.Set<T>().FirstOrDefaultAsync(e => EF.Property<Guid>(e, "SubmissionId") == liveSubmissionId);
        var draft = await _db.Set<T>().FirstOrDefaultAsync(e => EF.Property<Guid>(e, "SubmissionId") == draftSubmissionId && !e.IsDeleted);
        if (draft == null)
            return;
        if (live == null)
        {
            var clone = CloneScalars(draft);
            clone.Id = Guid.NewGuid();
            _db.Entry(clone).Property("SubmissionId").CurrentValue = liveSubmissionId;
            _db.Set<T>().Add(clone);
            return;
        }
        var values = _db.Entry(draft).CurrentValues.Clone();
        values["Id"] = live.Id;
        values["SubmissionId"] = liveSubmissionId;
        values["CreatedAt"] = live.CreatedAt;
        values["IsDeleted"] = false;
        values["DeletedAt"] = null;
        _db.Entry(live).CurrentValues.SetValues(values);
    }

    private static void SoftDelete(BaseEntity entity)
    {
        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
    }

    // ── Discard ─────────────────────────────────────────────────────────────

    public async Task DiscardDraftAsync(Guid draftQuoteId)
    {
        var quote = await _db.Set<Quote>().FirstOrDefaultAsync(q => q.Id == draftQuoteId);
        if (quote == null) return;
        var submission = await _db.Set<Submission>().FirstOrDefaultAsync(s => s.Id == quote.SubmissionId && s.EndorsingPolicyId != null);
        quote.Status = QuoteStatus.Cancelled;
        SoftDelete(quote);
        if (submission != null)
        {
            submission.Status = SubmissionStatus.Withdrawn;
            SoftDelete(submission);
        }
        await _db.SaveChangesAsync();
    }
}
