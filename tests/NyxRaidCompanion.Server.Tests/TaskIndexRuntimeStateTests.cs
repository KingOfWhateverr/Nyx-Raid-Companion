using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskIndexRuntimeStateTests
{
    [Fact]
    public void ReadyStateIsNotClaimedWhenReadyBuildsAreBlocked()
    {
        var state = new TaskIndexRuntimeState();
        state.MarkReady();

        var started = state.TryBeginBuild(blockIfReady: true);

        Assert.False(started);
        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void ReadyStateCanBeClaimedForManualRebuild()
    {
        var state = new TaskIndexRuntimeState();
        state.MarkReady();

        var started = state.TryBeginBuild(blockIfReady: false);

        Assert.True(started);
        Assert.False(state.TryBeginBuild(blockIfReady: false));
        Assert.Equal(TaskIndexRuntimeState.BuildState.Building, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void NewIndexContentInvalidatesCachedTree()
    {
        var state = new TaskIndexRuntimeState();
        state.StoreSuccessfulBuild(CreateIndex("index-a"), "hash-a", "filter-a");
        state.StoreTree(CreateTree("index-a"), "hash-a");

        Assert.True(state.TryGetCachedTree("hash-a", out _));

        state.StoreSuccessfulBuild(CreateIndex("index-b"), "hash-b", "filter-a");

        Assert.False(state.TryGetCachedTree("hash-a", out _));
    }

    [Fact]
    public void RuntimeStateInstancesDoNotShareBuildOrLogFlags()
    {
        var first = new TaskIndexRuntimeState();
        var second = new TaskIndexRuntimeState();

        Assert.True(first.TryBeginBuild(blockIfReady: false));
        Assert.Equal(TaskIndexRuntimeState.BuildState.NotStarted, second.GetBuildStateSnapshot().State);
        Assert.True(first.ShouldLogDbNotReady());
        Assert.True(second.ShouldLogDbNotReady());
    }

    [Fact]
    public void BuildTransitionsPublishOneCoherentSnapshot()
    {
        var state = new TaskIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false));
        var building = state.GetBuildStateSnapshot();
        state.MarkFailed("build failed");
        var failed = state.GetBuildStateSnapshot();

        Assert.Equal(TaskIndexRuntimeState.BuildState.Building, building.State);
        Assert.True(building.StartedUtcTicks > 0);
        Assert.Equal(0, building.CompletedUtcTicks);
        Assert.Null(building.LastError);
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, failed.State);
        Assert.Equal(building.StartedUtcTicks, failed.StartedUtcTicks);
        Assert.True(failed.CompletedUtcTicks > 0);
        Assert.Equal("build failed", failed.LastError);
    }

    [Fact]
    public void StaleCompletionCannotOverwriteNewerBuild()
    {
        var state = new TaskIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false, out var firstOperation));
        Assert.True(state.TryMarkReady(firstOperation));
        Assert.True(state.TryBeginBuild(blockIfReady: false, out var secondOperation));

        Assert.False(state.TryMarkReady(firstOperation));
        Assert.Equal(TaskIndexRuntimeState.BuildState.Building, state.GetBuildStateSnapshot().State);
        Assert.True(state.TryMarkReady(secondOperation));
        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void PipelineStartPreservesAnExistingBuildClaim()
    {
        var state = new TaskIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false, out var operationId));
        state.MarkBuildStarted();

        Assert.True(state.TryMarkReady(operationId));
        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    private static TaskIndexResponseDto CreateIndex(string version)
    {
        return new TaskIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(0, 0, 0),
            Tasks: []);
    }

    private static TaskTreeIndexResponseDto CreateTree(string version)
    {
        return new TaskTreeIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);
    }

    [Fact]
    public void SeventeenthFilterEvictsLeastRecentlyReadIndexAndTree()
    {
        var state = new TaskIndexRuntimeState();
        for (int i = 0; i < 16; i++)
        {
            var key = $"filter-{i}";
            state.StoreSuccessfulBuild(CreateIndex(key), key, key);
            state.StoreTree(key, key, CreateTree(key));
        }
        Assert.True(state.TryGetCachedIndex("filter-0", out _));
        state.StoreSuccessfulBuild(CreateIndex("new"), "new", "new");
        Assert.Equal(16, state.GetCachedFilterSignatures().Count);
        Assert.True(state.TryGetCachedTreeForFilter("filter-0", out _));
        Assert.False(state.TryGetCachedIndex("filter-1", out _));
        Assert.False(state.TryGetCachedTreeForFilter("filter-1", out _));
    }
}
