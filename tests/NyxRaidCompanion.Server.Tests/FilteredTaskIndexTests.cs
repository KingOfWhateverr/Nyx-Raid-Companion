using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class FilteredTaskIndexTests
{
    [Fact]
    public void TaskIndexRuntimeStateBlocksFailedToReadyOverwriteAndRetainsMultiFilterTreesSimultaneously()
    {
        var state = new TaskIndexRuntimeState();

        // TryMarkReady(opId) returns false and cannot overwrite BuildState.Failed back to Ready.
        Assert.True(state.TryBeginBuild(blockIfReady: false, out var opId));
        state.MarkFailed("fatal index error");
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, state.GetBuildStateSnapshot().State);

        Assert.False(state.TryMarkReady(opId));
        var afterAttempt = state.GetBuildStateSnapshot();
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, afterAttempt.State);
        Assert.Equal("fatal index error", afterAttempt.LastError);

        // Multi-filter cache retains both USEC|standard and BEAR|edge_of_darkness trees simultaneously.
        const string usecFilter = "side=usec|standard";
        const string bearFilter = "side=bear|edge_of_darkness";
        var usecIndex = CreateEmptyIndex("idx-usec-std");
        var bearIndex = CreateEmptyIndex("idx-bear-eod");
        var usecTree = CreateEmptyTree("idx-usec-std");
        var bearTree = CreateEmptyTree("idx-bear-eod");

        state.StoreSuccessfulBuild(usecIndex, "hash-usec-std", usecFilter);
        state.StoreTree(usecFilter, "hash-usec-std", usecTree);

        state.StoreSuccessfulBuild(bearIndex, "hash-bear-eod", bearFilter);
        state.StoreTree(bearFilter, "hash-bear-eod", bearTree);

        Assert.True(state.TryGetCachedIndex(usecFilter, out var cachedUsecIndex));
        Assert.True(state.TryGetCachedIndex(bearFilter, out var cachedBearIndex));
        Assert.Same(usecIndex, cachedUsecIndex);
        Assert.Same(bearIndex, cachedBearIndex);

        Assert.True(state.TryGetCachedTreeForFilter(usecFilter, out var cachedUsecTree));
        Assert.True(state.TryGetCachedTreeForFilter(bearFilter, out var cachedBearTree));
        Assert.Same(usecTree, cachedUsecTree);
        Assert.Same(bearTree, cachedBearTree);
    }

    private static TaskIndexResponseDto CreateEmptyIndex(string version)
        => new(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(0, 0, 0),
            Tasks: []);

    private static TaskTreeIndexResponseDto CreateEmptyTree(string version)
        => new(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);
}
