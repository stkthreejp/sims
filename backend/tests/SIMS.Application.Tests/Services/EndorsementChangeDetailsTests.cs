using SIMS.Infrastructure.Services;
using Xunit;

namespace SIMS.Application.Tests.Services;

public class EndorsementChangeDetailsTests
{
    private static (string, string?, string?) Added(string field, string value) => (field, null, value);

    [Fact]
    public void AddedAdditionalInterest_ReadsAsRoleAndScope()
    {
        var details = DocumentGenerationService.EndorsementChangeDetails("Additional interest", "Added",
        [
            Added("Additional Insured", "Yes"),
            Added("Applies To Type", "Blanket"),
            Added("Line Of Business", "GeneralLiability"),
            Added("Loss Payee", "No"),
            Added("Name", "Georgia Pacific"),
            Added("Named Insured", "No"),
            Added("Primary Non Contributory", "No"),
            Added("Waiver Of Subrogation", "No"),
        ]);

        Assert.Equal("Additional Insured (blanket)", details);
    }

    [Fact]
    public void AddedAdditionalInterest_ListsEveryRoleScheduleAndAddress()
    {
        var details = DocumentGenerationService.EndorsementChangeDetails("Additional interest", "Added",
        [
            Added("Additional Insured", "Yes"),
            Added("Waiver Of Subrogation", "Yes"),
            Added("Primary Non Contributory", "Yes"),
            Added("Applies To Type", "ScheduledItems"),
            Added("Scheduled Item Numbers", "1, 3"),
            Added("Address Line1", "10 Pine St"),
            Added("City", "Macon"),
            Added("State", "GA"),
            Added("Zip Code", "31201"),
        ]);

        Assert.Equal(
            "Additional Insured, Waiver of Subrogation, Primary and Non-Contributory (scheduled items 1, 3); 10 Pine St, Macon, GA 31201",
            details);
    }

    [Fact]
    public void RemovedAdditionalInterest_UsesBeforeValues()
    {
        var details = DocumentGenerationService.EndorsementChangeDetails("Additional interest", "Removed",
        [
            ("Waiver Of Subrogation", "Yes", null),
            ("Applies To Type", "Blanket", null),
        ]);

        Assert.Equal("Waiver of Subrogation (blanket)", details);
    }

    [Fact]
    public void ChangedRow_SplitsEnumWordsAndSkipsInternalFields()
    {
        var details = DocumentGenerationService.EndorsementChangeDetails("Additional interest", "Changed",
        [
            ("Applies To Type", "Blanket", "ScheduledItems"),
            ("Notes", null, "internal note"),
        ]);

        Assert.Equal("Applies To Type: Blanket to Scheduled Items", details);
    }

    [Fact]
    public void AddedOtherRow_ShowsYesFlagsByName()
    {
        var details = DocumentGenerationService.EndorsementChangeDetails("Vehicle", "Added",
        [
            Added("Year", "2020"),
            Added("Has Trailer", "Yes"),
            Added("Is Leased", "No"),
        ]);

        Assert.Equal("Year: 2020; Has Trailer", details);
    }
}
