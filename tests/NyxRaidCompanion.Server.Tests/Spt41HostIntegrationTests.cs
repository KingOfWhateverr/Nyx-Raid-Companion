using System.Reflection;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class Spt41HostIntegrationTests
{
    private const string FirstProfileId = "111111111111111111111111";
    private const string SecondProfileId = "222222222222222222222222";

    [Fact]
    public void TaskIndexWarmupUsesThePostLoadLifecycle()
    {
        Assert.True(typeof(IOnLoad).IsAssignableFrom(typeof(TaskIndexProvider)));

        var injectable = typeof(TaskIndexProvider).GetCustomAttribute<Injectable>();
        Assert.NotNull(injectable);
        Assert.Equal(OnLoadOrder.PostLoad + 100_000, injectable.TypePriority);
    }

    [Fact]
    public void ActiveProfileTrackerReturnsNullWithoutRecentActivity()
    {
        var tracker = CreateTracker(out _);

        Assert.Null(tracker.TryGetActiveProfileId());
    }

    [Fact]
    public void ActiveProfileTrackerUsesSptActivityAndPreferredProfile()
    {
        var tracker = CreateTracker(out var activity, out var timeUtil);
        var timestamp = timeUtil.GetTimeStamp();
        activity.AddActiveProfile(new MongoId(FirstProfileId), timestamp);
        activity.AddActiveProfile(new MongoId(SecondProfileId), timestamp);

        Assert.Equal(SecondProfileId, tracker.TryGetActiveProfileId(SecondProfileId));
    }

    [Fact]
    public void ActiveProfileSelectionKeepsAStillActiveStickyChoice()
    {
        var active = new[] { SecondProfileId, FirstProfileId };

        var selected = ActiveProfileTracker.SelectActiveProfileId(
            active,
            preferredProfileId: null,
            previousProfileId: SecondProfileId);

        Assert.Equal(SecondProfileId, selected);
    }

    [Fact]
    public void ActiveProfileSelectionMovesWhenTheStickyChoiceDisappears()
    {
        var selected = ActiveProfileTracker.SelectActiveProfileId(
            new[] { FirstProfileId },
            preferredProfileId: null,
            previousProfileId: SecondProfileId);

        Assert.Equal(FirstProfileId, selected);
    }

    [Fact]
    public void ActiveProfileSelectionKeepsManualPreferenceOnlyWhileItRemainsActive()
    {
        var overlappingSelection = ActiveProfileTracker.SelectActiveProfileId(
            new[] { FirstProfileId, SecondProfileId },
            preferredProfileId: FirstProfileId,
            previousProfileId: FirstProfileId);

        var selectionAfterOldProfileExpires = ActiveProfileTracker.SelectActiveProfileId(
            new[] { SecondProfileId },
            preferredProfileId: FirstProfileId,
            previousProfileId: overlappingSelection);

        Assert.Equal(FirstProfileId, overlappingSelection);
        Assert.Equal(SecondProfileId, selectionAfterOldProfileExpires);
    }

    private static ActiveProfileTracker CreateTracker(out ProfileActivityService activity)
        => CreateTracker(out activity, out _);

    private static ActiveProfileTracker CreateTracker(
        out ProfileActivityService activity,
        out TimeUtil timeUtil)
    {
        timeUtil = new TimeUtil();
        activity = new ProfileActivityService(timeUtil, null!);
        return new ActiveProfileTracker(activity);
    }
}
