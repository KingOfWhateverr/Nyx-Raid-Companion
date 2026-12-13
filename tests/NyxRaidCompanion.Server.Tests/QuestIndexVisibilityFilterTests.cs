using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class QuestIndexVisibilityFilterTests
{
    [Fact]
    public void NonEventQuestOnlyUsesProfileSideVisibility()
    {
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude("usec", "usec", null, Visibility()));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude("any", "bear", null, Visibility()));
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude("usec", "bear", null, Visibility()));
    }

    [Theory]
    [InlineData("general", false)]
    [InlineData("christmas", true)]
    [InlineData("halloween", false)]
    [InlineData("mortarStrikes", true)]
    [InlineData("unknown-mod-category", false)]
    public void EventCategoryUsesItsMatchingVisibilitySetting(string category, bool expected)
    {
        var metadata = Event(category);
        var visibility = Visibility(
            general: false,
            christmas: true,
            halloween: false,
            mortar: true);

        Assert.Equal(
            expected,
            QuestIndexVisibilityFilter.ShouldInclude("any", "usec", metadata, visibility));
    }

    [Fact]
    public void ConflictingAtomicComponentRequiresEveryCategoryToBeEnabled()
    {
        var metadata = Event("christmas", "mortarStrikes");

        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(christmas: true, mortar: false)));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(christmas: true, mortar: true)));
    }

    [Fact]
    public void EventWithNoCategoryFallsBackToMiscEventSetting()
    {
        var metadata = new QuestEventMetadataDto(false, ["gate"], []);

        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(general: false)));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(general: true)));
    }

    private static QuestEventMetadataDto Event(params string[] categories)
        => new(false, ["gate"], categories);

    private static QuestVisibilityStore.QuestVisibilitySettingsDto Visibility(
        bool general = true,
        bool christmas = true,
        bool halloween = true,
        bool mortar = true)
        => new(
            ShowAllEventQuests: general,
            ShowChristmasEventQuests: christmas,
            ShowHalloweenEventQuests: halloween,
            ShowMortarStrikesEventQuests: mortar,
            ShowArenaQuests: true);
}
