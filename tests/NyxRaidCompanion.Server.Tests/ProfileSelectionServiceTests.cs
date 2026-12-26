using NyxRaidCompanion.Server.Status;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ProfileSelectionServiceTests
{
    private const string FirstProfileId = "111111111111111111111111";
    private const string SecondProfileId = "222222222222222222222222";

    [Fact]
    public void StoredSelectionAlwaysWinsOverActivity()
    {
        var selected = ProfileSelectionService.SelectProfileId(
            [FirstProfileId, SecondProfileId],
            storedProfileId: FirstProfileId,
            activeProfileId: SecondProfileId);

        Assert.Equal(FirstProfileId, selected);
    }

    [Fact]
    public void ActivityInitializesSelectionWhenNothingIsStored()
    {
        var selected = ProfileSelectionService.SelectProfileId(
            [FirstProfileId, SecondProfileId],
            storedProfileId: null,
            activeProfileId: SecondProfileId);

        Assert.Equal(SecondProfileId, selected);
    }

    [Fact]
    public void MissingSelectionFallsBackToFirstSortedProfileId()
    {
        var selected = ProfileSelectionService.SelectProfileId(
            [SecondProfileId, FirstProfileId],
            storedProfileId: null,
            activeProfileId: null);

        Assert.Equal(FirstProfileId, selected);
    }
}
