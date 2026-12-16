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
    /// <summary>
    /// Lloyd's short-rate cancellation table for a one-year term (NMA2868 SLC-3 declaration,
    /// item 7): (last day in force of the band, percent of the one-year premium earned).
    /// </summary>
    private static readonly (int MaxDays, int Percent)[] LloydsShortRateTable =
    [
        (1, 5), (2, 6), (4, 7), (6, 8), (8, 9), (10, 10), (12, 11), (14, 12), (16, 13), (18, 14), (20, 15), (22, 16),
        (25, 17), (29, 18), (32, 19), (36, 20), (40, 21), (43, 22), (47, 23), (51, 24), (54, 25), (58, 26), (62, 27),
        (65, 28), (69, 29), (73, 30), (76, 31), (80, 32), (83, 33), (87, 34), (91, 35), (94, 36), (98, 37), (102, 38),
        (105, 39), (109, 40), (113, 41), (116, 42), (120, 43), (124, 44), (127, 45), (131, 46), (135, 47), (138, 48),
        (142, 49), (146, 50), (149, 51), (153, 52), (156, 53), (160, 54), (164, 55), (167, 56), (171, 57), (175, 58),
        (178, 59), (182, 60), (187, 61), (191, 62), (196, 63), (200, 64), (205, 65), (209, 66), (214, 67), (218, 68),
        (223, 69), (228, 70), (232, 71), (237, 72), (241, 73), (246, 74), (250, 75), (255, 76), (260, 77), (264, 78),
        (269, 79), (273, 80), (278, 81), (282, 82), (287, 83), (291, 84), (296, 85), (301, 86), (305, 87), (310, 88),
        (314, 89), (319, 90), (323, 91), (328, 92), (332, 93), (337, 94), (342, 95), (346, 96), (351, 97), (355, 98),
        (360, 99), (365, 100),
    ];

    /// <summary>Percent of the one-year premium earned after <paramref name="daysInForce"/> days, per the Lloyd's table.</summary>
    public static int LloydsShortRatePercent(int daysInForce)
    {
        if (daysInForce <= 0) return 0;
        foreach (var (maxDays, percent) in LloydsShortRateTable)
            if (daysInForce <= maxDays) return percent;
        return 100;
    }

    /// <summary>
    /// Short-rate earned premium under the NMA2868 rules. Up to one year in force (rule A): the
    /// table percent of the one-year premium. Beyond one year (rule B): the full one-year premium
    /// plus the rest earned pro-rata over the time beyond one year.
    /// </summary>
    private static decimal ShortRateEarned(decimal written, int termDays, int daysInForce)
    {
        if (termDays <= 365 || daysInForce <= 365)
        {
            var annual = termDays <= 365 ? written : written * 365m / termDays;
            return Math.Min(written, annual * LloydsShortRatePercent(daysInForce) / 100m);
        }
        var oneYear = written * 365m / termDays;
        return oneYear + (written - oneYear) * (daysInForce - 365) / (termDays - 365);
    }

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
            {
                var daysInForce = Math.Clamp(cancellationDate.DayNumber - termEffective.DayNumber, 0, termDays);
                var shortRateUnearned = Math.Max(0m, written - RoundDollars(ShortRateEarned(written, termDays, daysInForce)));
                // The table never earns less than pro-rata; guard against layer rounding.
                unearned = Math.Min(proRataUnearned, shortRateUnearned);
                penalty = proRataUnearned - unearned;
                break;
            }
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
