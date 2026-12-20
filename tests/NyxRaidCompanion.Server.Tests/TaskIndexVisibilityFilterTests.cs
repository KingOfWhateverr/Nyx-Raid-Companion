using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskIndexVisibilityFilterTests
{
    [Fact]
    public void NonEventTaskOnlyUsesProfileSideVisibility()
    {
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude("usec", "usec", null, Visibility()));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude("any", "bear", null, Visibility()));
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude("usec", "bear", null, Visibility()));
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
            TaskIndexVisibilityFilter.ShouldInclude("any", "usec", metadata, visibility));
    }

    [Fact]
    public void ConflictingAtomicComponentRequiresEveryCategoryToBeEnabled()
    {
        var metadata = Event("christmas", "mortarStrikes");

        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(christmas: true, mortar: false)));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(christmas: true, mortar: true)));
    }

    [Fact]
    public void EventWithNoCategoryFallsBackToMiscEventSetting()
    {
        var metadata = new TaskEventMetadataDto(false, ["gate"], []);

        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(general: false)));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            metadata,
            Visibility(general: true)));
    }

    private static TaskEventMetadataDto Event(params string[] categories)
        => new(false, ["gate"], categories);

    private static TaskVisibilityStore.TaskVisibilitySettingsDto Visibility(
        bool general = true,
        bool christmas = true,
        bool halloween = true,
        bool mortar = true)
        => new(
            schemaVersion: 1,
            christmasMode: christmas ? EventVisibilityModes.Show : EventVisibilityModes.Hide,
            halloweenMode: halloween ? EventVisibilityModes.Show : EventVisibilityModes.Hide,
            mortarStrikesMode: mortar ? EventVisibilityModes.Show : EventVisibilityModes.Hide,
            otherEventsMode: general ? EventVisibilityModes.Show : EventVisibilityModes.Hide,
            showArenaTasks: true);
}
