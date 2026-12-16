namespace SIMS.Application.Policies;

/// <summary>How unearned premium is returned on a cancellation (WS11).</summary>
public static class ReturnPremiumMethods
{
    public const string ProRata = "ProRata";
    public const string ShortRate = "ShortRate";
    public const string Flat = "Flat";

    public static readonly IReadOnlyList<string> All = [ProRata, ShortRate, Flat];

    /// <summary>Returns the canonical method name, or null when the value is not a known method.</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return ProRata;
        var compact = value.Replace("-", "").Replace(" ", "").Replace("_", "");
        return All.FirstOrDefault(m => string.Equals(m, compact, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// One slice of written premium: a posted invoice's gross premium and the date its cover starts.
/// Each slice is earned pro-rata from its own start date to the term expiration, so mid-term
/// endorsements (already pro-rated when they were invoiced) unwind correctly.
/// </summary>
public sealed record PremiumLayer(DateOnly EffectiveDate, decimal GrossPremium);

public sealed record ReturnPremiumCalculation(
    string Method,
    DateOnly TermEffectiveDate,
    DateOnly TermExpirationDate,
    DateOnly CancellationDate,
    int TermDays,
    int UnexpiredDays,
    decimal WrittenPremium,
    decimal ProRataUnearnedPremium,
    decimal ShortRatePenalty,
    decimal? MinimumEarnedPremiumPercent,
    decimal MinimumEarnedPremium,
    decimal EarnedPremium,
    /// <summary>Signed premium change for the cancellation transaction (zero or negative).</summary>
    decimal ReturnPremium);

public sealed record ReinstatementChargeCalculation(
    DateOnly CancellationDate,
    DateOnly ReinstatementDate,
    DateOnly TermExpirationDate,
    int LapseDays,
    decimal CancellationReturnPremium,
    /// <summary>Signed premium change for the reinstatement transaction (zero or positive).</summary>
    decimal ReinstatementPremium);

/// <summary>
/// Earned / return premium math for cancellations and the mirror charge for reinstatements.
/// Whole-dollar results (away from zero), matching endorsement pro-rata.
/// </summary>
public static class ReturnPremiumCalculator
{
    /// <summary>Short-rate keeps 10% of the pro-rata unearned premium as a penalty.</summary>
    public const decimal ShortRateRetentionFactor = 0.10m;

    public static ReturnPremiumCalculation Calculate(
        DateOnly termEffective,
        DateOnly termExpiration,
        DateOnly cancellationDate,
        IReadOnlyCollection<PremiumLayer> layers,
        string method,
        decimal? minimumEarnedPremiumPercent = null)
    {
        var canonical = ReturnPremiumMethods.Normalize(method)
            ?? throw new ArgumentException($"Unknown return premium method '{method}'.", nameof(method));
        if (minimumEarnedPremiumPercent is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(nameof(minimumEarnedPremiumPercent), "Minimum earned premium percent must be between 0 and 100.");

        var termDays = Math.Max(1, termExpiration.DayNumber - termEffective.DayNumber);
        var unexpiredDays = Math.Clamp(termExpiration.DayNumber - cancellationDate.DayNumber, 0, termDays);
        var written = layers.Sum(l => l.GrossPremium);

        decimal proRataUnearned = 0m;
        foreach (var layer in layers)
        {
            var layerStart = layer.EffectiveDate < termEffective ? termEffective : layer.EffectiveDate;
            if (cancellationDate <= layerStart)
            {
                proRataUnearned += layer.GrossPremium; // cover had not started: fully unearned
                continue;
            }
            var layerDays = termExpiration.DayNumber - layerStart.DayNumber;
            if (layerDays <= 0) continue;
            var remaining = Math.Clamp(termExpiration.DayNumber - cancellationDate.DayNumber, 0, layerDays);
            proRataUnearned += layer.GrossPremium * remaining / layerDays;
        }
        proRataUnearned = RoundDollars(proRataUnearned);

        decimal unearned;
        decimal penalty = 0m;
        decimal minimumEarned = 0m;
        switch (canonical)
        {
            case ReturnPremiumMethods.Flat:
                unearned = written;
                break;
            case ReturnPremiumMethods.ShortRate:
                penalty = RoundDollars(proRataUnearned * ShortRateRetentionFactor);
                unearned = proRataUnearned - penalty;
                break;
            default:
                unearned = proRataUnearned;
                break;
        }

        if (canonical != ReturnPremiumMethods.Flat && minimumEarnedPremiumPercent is > 0m && written > 0m)
        {
            minimumEarned = RoundDollars(written * minimumEarnedPremiumPercent.Value / 100m);
            var maxReturn = Math.Max(0m, written - minimumEarned);
            if (unearned > maxReturn) unearned = maxReturn;
        }

        // Never return more than was written, and never charge on a cancellation.
        unearned = Math.Clamp(unearned, 0m, Math.Max(0m, written));

        return new ReturnPremiumCalculation(
            canonical,
            termEffective,
            termExpiration,
            cancellationDate,
            termDays,
            unexpiredDays,
            written,
            proRataUnearned,
            penalty,
            minimumEarnedPremiumPercent,
            minimumEarned,
            written - unearned,
            unearned == 0m ? 0m : -unearned);
    }

    /// <summary>
    /// The mirror of a cancellation's return premium. Reinstating on the cancellation date
    /// re-charges exactly what was returned (cancel + reinstate nets to zero). PolicyService only
    /// allows that case (a later restart is a rewrite); the pro-rata lapse branch is kept for
    /// completeness.
    /// </summary>
    public static ReinstatementChargeCalculation CalculateReinstatement(
        DateOnly cancellationDate,
        DateOnly reinstatementDate,
        DateOnly termExpiration,
        decimal cancellationReturnPremium)
    {
        var returned = Math.Abs(cancellationReturnPremium);
        var lapseDays = Math.Max(0, reinstatementDate.DayNumber - cancellationDate.DayNumber);
        decimal charge;
        if (lapseDays == 0)
        {
            charge = returned;
        }
        else
        {
            var unexpiredAtCancel = termExpiration.DayNumber - cancellationDate.DayNumber;
            var unexpiredAtReinstate = Math.Max(0, termExpiration.DayNumber - reinstatementDate.DayNumber);
            charge = unexpiredAtCancel <= 0 ? 0m : RoundDollars(returned * unexpiredAtReinstate / unexpiredAtCancel);
        }

        return new ReinstatementChargeCalculation(
            cancellationDate,
            reinstatementDate,
            termExpiration,
            lapseDays,
            cancellationReturnPremium,
            charge);
    }

    private static decimal RoundDollars(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);
}
