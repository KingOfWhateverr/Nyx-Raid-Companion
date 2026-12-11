using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestIndexRuntimeStateTests
{
    [Fact]
    public void ReadyStateIsNotClaimedWhenReadyBuildsAreBlocked()
    {
        var state = new QuestIndexRuntimeState();
        state.MarkReady();

        var started = state.TryBeginBuild(blockIfReady: true);

        Assert.False(started);
        Assert.Equal(QuestIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void ReadyStateCanBeClaimedForManualRebuild()
    {
        var state = new QuestIndexRuntimeState();
        state.MarkReady();

        var started = state.TryBeginBuild(blockIfReady: false);

        Assert.True(started);
        Assert.False(state.TryBeginBuild(blockIfReady: false));
        Assert.Equal(QuestIndexRuntimeState.BuildState.Building, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void NewIndexContentInvalidatesCachedTree()
    {
        var state = new QuestIndexRuntimeState();
        state.StoreSuccessfulBuild(CreateIndex("index-a"), "hash-a", "filter-a", CreateConditionDiagnostics(), CreateMinLevelDiagnostics());
        state.StoreTree(CreateTree("index-a"), "hash-a");

        Assert.True(state.TryGetCachedTree("hash-a", out _));

        state.StoreSuccessfulBuild(CreateIndex("index-b"), "hash-b", "filter-a", CreateConditionDiagnostics(), CreateMinLevelDiagnostics());

        Assert.False(state.TryGetCachedTree("hash-a", out _));
    }

    [Fact]
    public void RuntimeStateInstancesDoNotShareBuildOrLogFlags()
    {
        var first = new QuestIndexRuntimeState();
        var second = new QuestIndexRuntimeState();

        Assert.True(first.TryBeginBuild(blockIfReady: false));
        Assert.Equal(QuestIndexRuntimeState.BuildState.NotStarted, second.GetBuildStateSnapshot().State);
        Assert.True(first.ShouldLogDbNotReady());
        Assert.True(second.ShouldLogDbNotReady());
    }

    [Fact]
    public void BuildTransitionsPublishOneCoherentSnapshot()
    {
        var state = new QuestIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false));
        var building = state.GetBuildStateSnapshot();
        state.MarkFailed("build failed");
        var failed = state.GetBuildStateSnapshot();

        Assert.Equal(QuestIndexRuntimeState.BuildState.Building, building.State);
        Assert.True(building.StartedUtcTicks > 0);
        Assert.Equal(0, building.CompletedUtcTicks);
        Assert.Null(building.LastError);
        Assert.Equal(QuestIndexRuntimeState.BuildState.Failed, failed.State);
        Assert.Equal(building.StartedUtcTicks, failed.StartedUtcTicks);
        Assert.True(failed.CompletedUtcTicks > 0);
        Assert.Equal("build failed", failed.LastError);
    }

    [Fact]
    public void StaleCompletionCannotOverwriteNewerBuild()
    {
        var state = new QuestIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false, out var firstOperation));
        Assert.True(state.TryMarkReady(firstOperation));
        Assert.True(state.TryBeginBuild(blockIfReady: false, out var secondOperation));

        Assert.False(state.TryMarkReady(firstOperation));
        Assert.Equal(QuestIndexRuntimeState.BuildState.Building, state.GetBuildStateSnapshot().State);
        Assert.True(state.TryMarkReady(secondOperation));
        Assert.Equal(QuestIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void PipelineStartPreservesAnExistingBuildClaim()
    {
        var state = new QuestIndexRuntimeState();

        Assert.True(state.TryBeginBuild(blockIfReady: false, out var operationId));
        state.MarkBuildStarted();

        Assert.True(state.TryMarkReady(operationId));
        Assert.Equal(QuestIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    private static QuestIndexResponseDto CreateIndex(string version)
    {
        return new QuestIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestIndexStatsDto(0, 0, 0),
            Quests: []);
    }

    private static QuestTreeIndexResponseDto CreateTree(string version)
    {
        return new QuestTreeIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);
    }

    private static ConditionDiagnosticsResponseDto CreateConditionDiagnostics()
    {
        return new ConditionDiagnosticsResponseDto(
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            MapCatalog: new MapCatalogDiagnosticsDto(false, null, 0),
            ConditionTypes: [],
            UnknownConditionTypes: new Dictionary<string, int>(),
            MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
    }

    private static MinLevelDiagnosticsResponseDto CreateMinLevelDiagnostics()
    {
        return new MinLevelDiagnosticsResponseDto(
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            MaxValidLevel: 79,
            InvalidExtractedCount: 0,
            InvalidExtracted: []);
    }
}
