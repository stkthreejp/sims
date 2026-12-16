using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SIMS.Application.Common;
using SIMS.Application.DTOs.Quotes;
using SIMS.Application.Interfaces.Services;
using SIMS.Domain.Entities;
using SIMS.Domain.Entities.Rating;
using SIMS.Domain.Enums;

namespace SIMS.Application.Services;

public class QuotePolicyFormSelectionService : IQuotePolicyFormSelectionService
{
    private readonly IServiceProvider _sp;

    public QuotePolicyFormSelectionService(IServiceProvider sp)
    {
        _sp = sp;
    }

    private DbContext Db => (DbContext)_sp.GetService(typeof(DbContext))!;

    public async Task<Result<IReadOnlyList<QuotePolicyFormSelectionDto>>> GetOrSeedAsync(Guid quoteId)
    {
        var hasSelections = await Db.Set<QuotePolicyFormSelection>().AnyAsync(f => f.QuoteId == quoteId);
        if (!hasSelections)
            return await ResetFromPackageAsync(quoteId);

        await SyncConditionalFormsAsync(quoteId);
        return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Success(await GetSelectionsAsync(quoteId));
    }

    /// <summary>
    /// Re-evaluates the package's Conditional forms against the quote as it stands now. The form list is
    /// seeded the first time the Forms tab opens, often before AI counts, named interests or endorsement
    /// limits are entered, so a form whose trigger became true later must be added and a system-added
    /// one whose trigger became false must drop off. Rows a user added, and Mandatory/AdHoc rows, are
    /// left alone; a triggered row the user unticked stays unticked.
    /// </summary>
    private async Task SyncConditionalFormsAsync(Guid quoteId)
    {
        var quote = await LoadQuoteForTriggersAsync(quoteId);
        // Forms are fixed once bound (bind runs this sync first); later submission edits such as
        // endorsements must not reshape a bound policy's packet.
        if (quote == null || quote.Status is QuoteStatus.Bound or QuoteStatus.Cancelled or QuoteStatus.Declined or QuoteStatus.Expired)
            return;

        var package = await FindPackageAsync(quote);
        if (package == null)
            return;

        var snapshot = await LatestSnapshotAsync(quoteId);
        var selections = await Db.Set<QuotePolicyFormSelection>().Where(f => f.QuoteId == quoteId).ToListAsync();
        var conditional = package.Forms.Where(f => f.FormType == PolicyFormType.Conditional).ToList();
        var changed = false;

        foreach (var form in conditional)
        {
            var fires = EvaluateTriggerCondition(form.TriggerConditionJson, quote, snapshot);
            var rows = selections.Where(s => s.PolicyFormTemplateId == form.PolicyFormTemplateId).ToList();

            if (fires && rows.Count == 0)
            {
                var row = new QuotePolicyFormSelection
                {
                    QuoteId = quoteId,
                    PolicyFormTemplateId = form.PolicyFormTemplateId,
                    SequenceOrder = 0,
                    FormType = form.FormType,
                    IsIncluded = true,
                    IsSystemGenerated = true,
                    TriggerConditionJson = form.TriggerConditionJson,
                    Notes = form.Notes,
                };
                Db.Set<QuotePolicyFormSelection>().Add(row);
                selections.Add(row);
                changed = true;
            }
            else if (!fires)
            {
                foreach (var row in rows.Where(r => r.IsSystemGenerated && r.FormType == PolicyFormType.Conditional))
                {
                    Db.Set<QuotePolicyFormSelection>().Remove(row);
                    selections.Remove(row);
                    changed = true;
                }
            }
        }

        if (!changed)
            return;

        // Keep the packet in package order; forms not in the package keep their place after them.
        var packageOrder = package.Forms
            .GroupBy(f => f.PolicyFormTemplateId)
            .ToDictionary(g => g.Key, g => g.Min(f => f.SequenceOrder));
        var sequence = 1;
        foreach (var row in selections
                     .OrderBy(r => packageOrder.TryGetValue(r.PolicyFormTemplateId, out var order) ? order : int.MaxValue)
                     .ThenBy(r => r.SequenceOrder))
        {
            row.SequenceOrder = sequence++;
        }

        await Db.SaveChangesAsync();
    }

    private Task<Quote?> LoadQuoteForTriggersAsync(Guid quoteId)
        => Db.Set<Quote>()
            .Include(q => q.Submission).ThenInclude(s => s.AdditionalInterests)
            .Include(q => q.Submission).ThenInclude(s => s.Insured)
            .Include(q => q.Submission).ThenInclude(s => s.Locations)
            .Include(q => q.Submission).ThenInclude(s => s.GLClassifications)
            .Include(q => q.Submission).ThenInclude(s => s.GLCoverages)
            .Include(q => q.Submission).ThenInclude(s => s.AdditionalInterestBlankets)
            .FirstOrDefaultAsync(q => q.Id == quoteId);

    private Task<QuoteRatingSnapshot?> LatestSnapshotAsync(Guid quoteId)
        => Db.Set<QuoteRatingSnapshot>()
            .Where(s => s.QuoteId == quoteId)
            .OrderByDescending(s => s.RatedAt)
            .FirstOrDefaultAsync();

    private Task<PolicyPackageConfiguration?> FindPackageAsync(Quote quote)
    {
        var state = ResolvePackageState(quote);
        return Db.Set<PolicyPackageConfiguration>()
            .Include(p => p.Forms).ThenInclude(f => f.PolicyFormTemplate)
            .Where(p => p.IsActive
                && p.CarrierId == quote.CarrierId
                && p.LineOfBusiness == quote.LineOfBusiness
                && (p.State == state || p.State == null)
                && (p.ProgramConfigurationId == quote.ProgramId || p.ProgramConfigurationId == null))
            .OrderByDescending(p => p.ProgramConfigurationId == quote.ProgramId ? 1 : 0)
            .ThenByDescending(p => p.State == state ? 1 : 0)
            .ThenByDescending(p => p.UpdatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<Result<IReadOnlyList<QuotePolicyFormSelectionDto>>> SaveAsync(Guid quoteId, IReadOnlyList<QuotePolicyFormSelectionUpsertDto> forms)
    {
        var quoteExists = await Db.Set<Quote>().AnyAsync(q => q.Id == quoteId);
        if (!quoteExists)
            return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Failure("NOT_FOUND", "Quote not found.");

        if (forms.Any(f => f.PolicyFormTemplateId == Guid.Empty || f.SequenceOrder <= 0))
            return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Failure("VALIDATION", "Each form needs a template and sequence.");

        var templateIds = forms.Select(f => f.PolicyFormTemplateId).Distinct().ToList();
        var templateCount = await Db.Set<PolicyFormTemplate>().CountAsync(f => templateIds.Contains(f.Id));
        if (templateCount != templateIds.Count)
            return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Failure("VALIDATION", "One or more selected forms were not found.");

        var existing = await Db.Set<QuotePolicyFormSelection>().Where(f => f.QuoteId == quoteId).ToListAsync();
        Db.Set<QuotePolicyFormSelection>().RemoveRange(existing);

        foreach (var form in forms.OrderBy(f => f.SequenceOrder))
        {
            Db.Set<QuotePolicyFormSelection>().Add(new QuotePolicyFormSelection
            {
                QuoteId = quoteId,
                PolicyFormTemplateId = form.PolicyFormTemplateId,
                SequenceOrder = form.SequenceOrder,
                FormType = form.FormType,
                IsIncluded = form.IsIncluded,
                IsSystemGenerated = form.IsSystemGenerated,
                TriggerConditionJson = string.IsNullOrWhiteSpace(form.TriggerConditionJson) ? null : form.TriggerConditionJson.Trim(),
                Notes = form.Notes?.Trim(),
            });
        }

        await Db.SaveChangesAsync();
        return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Success(await GetSelectionsAsync(quoteId));
    }

    public async Task<Result<IReadOnlyList<QuotePolicyFormSelectionDto>>> ResetFromPackageAsync(Guid quoteId)
    {
        var quote = await LoadQuoteForTriggersAsync(quoteId);

        if (quote == null)
            return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Failure("NOT_FOUND", "Quote not found.");

        var existing = await Db.Set<QuotePolicyFormSelection>().Where(f => f.QuoteId == quoteId).ToListAsync();
        Db.Set<QuotePolicyFormSelection>().RemoveRange(existing);

        var snapshot = await LatestSnapshotAsync(quoteId);
        var package = await FindPackageAsync(quote);

        if (package != null)
        {
            var sequence = 1;
            foreach (var form in package.Forms.OrderBy(f => f.SequenceOrder).Where(f => ShouldIncludePackageForm(f, quote, snapshot)))
            {
                Db.Set<QuotePolicyFormSelection>().Add(new QuotePolicyFormSelection
                {
                    QuoteId = quoteId,
                    PolicyFormTemplateId = form.PolicyFormTemplateId,
                    SequenceOrder = sequence++,
                    FormType = form.FormType,
                    IsIncluded = true,
                    IsSystemGenerated = true,
                    TriggerConditionJson = form.TriggerConditionJson,
                    Notes = form.Notes,
                });
            }
        }

        await Db.SaveChangesAsync();
        return Result<IReadOnlyList<QuotePolicyFormSelectionDto>>.Success(await GetSelectionsAsync(quoteId));
    }

    private async Task<IReadOnlyList<QuotePolicyFormSelectionDto>> GetSelectionsAsync(Guid quoteId)
    {
        return await Db.Set<QuotePolicyFormSelection>()
            .Include(f => f.PolicyFormTemplate)
            .Where(f => f.QuoteId == quoteId)
            .OrderBy(f => f.SequenceOrder)
            .Select(f => new QuotePolicyFormSelectionDto
            {
                Id = f.Id,
                QuoteId = f.QuoteId,
                PolicyFormTemplateId = f.PolicyFormTemplateId,
                FormNumber = f.PolicyFormTemplate.FormNumber,
                FormName = f.PolicyFormTemplate.Name,
                EditionDate = f.PolicyFormTemplate.EditionDate,
                SequenceOrder = f.SequenceOrder,
                FormType = f.FormType,
                IsIncluded = f.IsIncluded,
                IsSystemGenerated = f.IsSystemGenerated,
                TriggerConditionJson = f.TriggerConditionJson,
                Notes = f.Notes,
            })
            .ToListAsync();
    }

    private static bool ShouldIncludePackageForm(PolicyPackageForm packageForm, Quote quote, QuoteRatingSnapshot? snapshot)
        => packageForm.FormType switch
        {
            PolicyFormType.Mandatory => true,
            PolicyFormType.AdHoc => false,
            PolicyFormType.Conditional => EvaluateTriggerCondition(packageForm.TriggerConditionJson, quote, snapshot),
            _ => false,
        };

    private static bool EvaluateTriggerCondition(string? triggerConditionJson, Quote quote, QuoteRatingSnapshot? snapshot)
    {
        if (string.IsNullOrWhiteSpace(triggerConditionJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(triggerConditionJson);
            return EvaluateTriggerNode(doc.RootElement, quote, snapshot);
        }
        catch
        {
            return false;
        }
    }

    private static bool EvaluateTriggerNode(JsonElement node, Quote quote, QuoteRatingSnapshot? snapshot)
    {
        if (node.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Array)
            return all.EnumerateArray().All(child => EvaluateTriggerNode(child, quote, snapshot));

        if (node.TryGetProperty("any", out var any) && any.ValueKind == JsonValueKind.Array)
            return any.EnumerateArray().Any(child => EvaluateTriggerNode(child, quote, snapshot));

        if (!node.TryGetProperty("path", out var pathElement) || pathElement.ValueKind != JsonValueKind.String)
            return false;

        var actual = GetTriggerValue(pathElement.GetString(), quote, snapshot);
        if (actual == null)
            return false;

        if (node.TryGetProperty("equals", out var equals))
            return TriggerValuesEqual(actual, equals);

        if (node.TryGetProperty("notEquals", out var notEquals))
            return !TriggerValuesEqual(actual, notEquals);

        if (node.TryGetProperty("greaterThan", out var greaterThan) && TryGetDecimal(actual, out var actualDecimal) && TryGetDecimal(greaterThan, out var greaterThanDecimal))
            return actualDecimal > greaterThanDecimal;

        if (node.TryGetProperty("lessThan", out var lessThan) && TryGetDecimal(actual, out actualDecimal) && TryGetDecimal(lessThan, out var lessThanDecimal))
            return actualDecimal < lessThanDecimal;

        return false;
    }

    private static object? GetTriggerValue(string? path, Quote quote, QuoteRatingSnapshot? snapshot)
        => path switch
        {
            "Rating.DebrisRemoval" => snapshot?.DebrisRemoval,
            "Rating.RentalReimbursement" => snapshot?.RentalReimbursement,
            "Rating.TowingStorageRecovery" => snapshot?.TowingStorageRecovery,
            "Rating.NewlyAcquiredEquipment" => snapshot?.NewlyAcquiredEquipment,
            "Rating.Tria" => snapshot?.Tria,
            "Rating.EndorsementPremium" => snapshot?.EndorsementPremium,
            "Rating.GrandTotalPremium" => snapshot?.GrandTotalPremium,
            "Quote.TotalPremium" => quote.TotalPremium,
            "Quote.PremiumAmount" => quote.PremiumAmount,
            "Quote.IsFilingState" => quote.IsFilingState,
            "Quote.LineOfBusiness" => quote.LineOfBusiness.ToString(),
            "Submission.State" => ResolvePackageState(quote),
            "Submission.LossPayeeCount" => quote.Submission.AdditionalInterests.Count(i => !i.IsDeleted && i.LineOfBusiness == quote.LineOfBusiness && i.LossPayee),
            "Submission.GLClassificationCount" => quote.Submission.GLClassifications.Count(c => !c.IsDeleted),
            "Submission.GLIncludeTria" => quote.Submission.GLCoverages?.IncludeTria,
            "Submission.GLLoggingLumberingLimit" => quote.Submission.GLCoverages?.LoggingLumberingLimit ?? 0m,
            "Submission.NamedInsuredCount" => NamedInterests(quote).Count(i => i.NamedInsured),
            "Submission.BlanketAdditionalInsured" => HasBlanket(quote, b => b.AdditionalInsured, gl => gl.AiBlanket),
            "Submission.BlanketWaiverOfSubrogation" => HasBlanket(quote, b => b.WaiverOfSubrogation, gl => gl.WosBlanket),
            "Submission.PrimaryNonContributory" => HasBlanket(quote, b => b.PrimaryNonContributory, gl => gl.PrimaryNonContributory)
                || NamedInterests(quote).Any(i => i.PrimaryNonContributory),
            "Submission.ScheduledAdditionalInsuredCount" => ScheduledCount(quote, i => i.AdditionalInsured, gl => gl.AiIndividualCount),
            "Submission.ScheduledWaiverOfSubrogationCount" => ScheduledCount(quote, i => i.WaiverOfSubrogation, gl => gl.WosIndividualCount),
            _ => null,
        };

    // Blanket AI/WOS/PNC can be set two ways: the Additional Interests "blanket" row for the quote's line,
    // or (GL only) the blanket flags on GL coverages. Either one counts.
    private static bool HasBlanket(
        Quote quote,
        Func<SubmissionAdditionalInterestBlanket, bool> blanketFlag,
        Func<SubmissionGLCoverages, bool> glFlag)
        => quote.Submission.AdditionalInterestBlankets.Any(b => !b.IsDeleted && b.LineOfBusiness == quote.LineOfBusiness && blanketFlag(b))
           || (quote.LineOfBusiness == PolicyLineOfBusiness.GeneralLiability
               && quote.Submission.GLCoverages is { } gl
               && glFlag(gl));

    private static IEnumerable<SubmissionAdditionalInterest> NamedInterests(Quote quote)
        => quote.Submission.AdditionalInterests.Where(i => !i.IsDeleted && i.LineOfBusiness == quote.LineOfBusiness);

    // Scheduled (named) interests for the quote's line. On GL the count entered at quote stands in
    // until the named records are added, matching how rating counts them (records supersede the count).
    private static int ScheduledCount(
        Quote quote,
        Func<SubmissionAdditionalInterest, bool> role,
        Func<SubmissionGLCoverages, int> glCount)
    {
        var named = NamedInterests(quote).Count(role);
        if (quote.LineOfBusiness != PolicyLineOfBusiness.GeneralLiability || quote.Submission.GLCoverages is not { } gl)
            return named;
        return Math.Max(named, glCount(gl));
    }

    private static string ResolvePackageState(Quote quote)
        => (quote.Submission.Insured.State ?? ExtractState(quote.Submission.Locations.FirstOrDefault()?.Address) ?? string.Empty)
            .Trim()
            .ToUpperInvariant();

    private static string? ExtractState(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        var parts = address.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return null;

        var stateZip = parts[^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return stateZip.FirstOrDefault(p => p.Length == 2);
    }

    private static bool TriggerValuesEqual(object actual, JsonElement expected)
    {
        if (actual is bool boolValue && expected.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return boolValue == expected.GetBoolean();

        if (TryGetDecimal(actual, out var actualDecimal) && TryGetDecimal(expected, out var expectedDecimal))
            return actualDecimal == expectedDecimal;

        return string.Equals(Convert.ToString(actual), expected.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetDecimal(object value, out decimal result)
    {
        if (value is JsonElement element)
            return TryGetDecimal(element, out result);

        if (value is decimal d)
        {
            result = d;
            return true;
        }

        return decimal.TryParse(Convert.ToString(value), out result);
    }

    private static bool TryGetDecimal(JsonElement value, out decimal result)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out result))
            return true;
        if (value.ValueKind == JsonValueKind.String)
            return decimal.TryParse(value.GetString(), out result);
        result = default;
        return false;
    }
}
