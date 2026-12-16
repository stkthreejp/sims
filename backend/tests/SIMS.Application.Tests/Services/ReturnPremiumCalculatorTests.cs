using SIMS.Application.Policies;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class ReturnPremiumCalculatorTests
{
    private static readonly DateOnly Effective = new(2026, 1, 1);
    private static readonly DateOnly Expiration = new(2027, 1, 1); // 365-day term

    [Fact]
    public void ProRata_ReturnsUnexpiredShareOfWrittenPremium()
    {
        var result = ReturnPremiumCalculator.Calculate(
            Effective, Expiration, new DateOnly(2026, 7, 1), [new PremiumLayer(Effective, 1000m)], ReturnPremiumMethods.ProRata);

        Assert.Equal(365, result.TermDays);
        Assert.Equal(184, result.UnexpiredDays);
        Assert.Equal(1000m, result.WrittenPremium);
        Assert.Equal(504m, result.ProRataUnearnedPremium); // 1000 x 184/365 = 504.11
        Assert.Equal(-504m, result.ReturnPremium);
        Assert.Equal(496m, result.EarnedPremium);
    }

    [Fact]
    public void ProRata_UnwindsMidTermEndorsementLayersFromTheirOwnStartDates()
    {
        // NB 1000 for the year; +500 AP endorsement effective 2026-07-01 (already pro-rated when invoiced).
        var layers = new[] { new PremiumLayer(Effective, 1000m), new PremiumLayer(new DateOnly(2026, 7, 1), 500m) };

        var atEndorsement = ReturnPremiumCalculator.Calculate(Effective, Expiration, new DateOnly(2026, 7, 1), layers, ReturnPremiumMethods.ProRata);
        var beforeEndorsement = ReturnPremiumCalculator.Calculate(Effective, Expiration, new DateOnly(2026, 4, 1), layers, ReturnPremiumMethods.ProRata);

        Assert.Equal(-1004m, atEndorsement.ReturnPremium);   // 504 + all 500 of the endorsement
        Assert.Equal(-1253m, beforeEndorsement.ReturnPremium); // 1000 x 275/365 = 753.42 + 500 (cover not started)
    }

    [Fact]
    public void ProRata_ReturnEndorsementLayerReducesTheReturn()
    {
        var layers = new[] { new PremiumLayer(Effective, 1000m), new PremiumLayer(new DateOnly(2026, 7, 1), -200m) };

        var result = ReturnPremiumCalculator.Calculate(Effective, Expiration, new DateOnly(2026, 10, 1), layers, ReturnPremiumMethods.ProRata);

        // 1000 x 92/365 = 252.05; -200 x 92/184 = -100
        Assert.Equal(800m, result.WrittenPremium);
        Assert.Equal(-152m, result.ReturnPremium);
    }

    [Fact]
    public void ShortRate_UsesTheLloydsDaysTable()
    {
        // 2026-01-01 to 2026-07-01 = 181 days in force -> 60% earned per NMA2868 (179-182 days).
        var result = ReturnPremiumCalculator.Calculate(
            Effective, Expiration, new DateOnly(2026, 7, 1), [new PremiumLayer(Effective, 1000m)], "short-rate");

        Assert.Equal(ReturnPremiumMethods.ShortRate, result.Method);
        Assert.Equal(600m, result.EarnedPremium);
        Assert.Equal(-400m, result.ReturnPremium);
        Assert.Equal(104m, result.ShortRatePenalty); // pro-rata would have returned 504
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 5)]
    [InlineData(3, 7)]
    [InlineData(30, 19)]
    [InlineData(91, 35)]
    [InlineData(183, 61)]
    [InlineData(273, 80)]
    [InlineData(361, 100)]
    [InlineData(366, 100)]
    public void LloydsShortRateTable_Bands(int days, int percent)
        => Assert.Equal(percent, ReturnPremiumCalculator.LloydsShortRatePercent(days));

    [Fact]
    public void ShortRate_MultiYearTermEarnsOneYearPlusProRataBeyond()
    {
        // 730-day term, cancelled after 547 days: one-year premium 500 + 500 x 182/365 = 749.32.
        var result = ReturnPremiumCalculator.Calculate(
            Effective, new DateOnly(2028, 1, 1), new DateOnly(2027, 7, 2), [new PremiumLayer(Effective, 1000m)], ReturnPremiumMethods.ShortRate);

        Assert.Equal(730, result.TermDays);
        Assert.Equal(-251m, result.ReturnPremium);
    }

    [Fact]
    public void Flat_ReturnsEverythingWritten()
    {
        var result = ReturnPremiumCalculator.Calculate(
            Effective, Expiration, new DateOnly(2026, 3, 1), [new PremiumLayer(Effective, 1000m), new PremiumLayer(new DateOnly(2026, 2, 1), 120m)], ReturnPremiumMethods.Flat);

        Assert.Equal(-1120m, result.ReturnPremium);
        Assert.Equal(0m, result.EarnedPremium);
    }

    [Fact]
    public void MinimumEarnedPremium_CapsTheReturn()
    {
        var result = ReturnPremiumCalculator.Calculate(
            Effective, Expiration, new DateOnly(2026, 2, 1), [new PremiumLayer(Effective, 1000m)], ReturnPremiumMethods.ProRata, 25m);

        Assert.Equal(250m, result.MinimumEarnedPremium);
        Assert.Equal(-750m, result.ReturnPremium); // pro-rata would have returned 915
        Assert.Equal(250m, result.EarnedPremium);
    }

    [Fact]
    public void CancellingOnExpiration_ReturnsNothing()
    {
        var result = ReturnPremiumCalculator.Calculate(
            Effective, Expiration, Expiration, [new PremiumLayer(Effective, 1000m)], ReturnPremiumMethods.ProRata);

        Assert.Equal(0m, result.ReturnPremium);
    }

    [Fact]
    public void UnknownMethod_IsRejected()
    {
        Assert.Null(ReturnPremiumMethods.Normalize("Rule of 78"));
        Assert.Throws<ArgumentException>(() => ReturnPremiumCalculator.Calculate(
            Effective, Expiration, new DateOnly(2026, 7, 1), [new PremiumLayer(Effective, 1000m)], "Rule of 78"));
    }

    [Fact]
    public void Reinstatement_OnCancellationDate_MirrorsTheReturnExactly()
    {
        var result = ReturnPremiumCalculator.CalculateReinstatement(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 1), Expiration, -454m);

        Assert.Equal(0, result.LapseDays);
        Assert.Equal(454m, result.ReinstatementPremium);
    }

    [Fact]
    public void Reinstatement_AfterALapse_ChargesFromTheReinstatementDate()
    {
        var result = ReturnPremiumCalculator.CalculateReinstatement(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 15), Expiration, -504m);

        Assert.Equal(14, result.LapseDays);
        Assert.Equal(466m, result.ReinstatementPremium); // 504 x 170/184 = 465.65
    }
}
