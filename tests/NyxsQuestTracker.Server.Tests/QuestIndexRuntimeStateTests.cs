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

    private static QuestIndexResponseDto CreateIndex(string version)
    {
        return new QuestIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestIndexStatsDto(0, 0, 0),
            Quests: []);
    }

    private static QuestTreeIndexResponseDto CreateTree(string version)
    {
        return new QuestTreeIndexResponseDto(
            ApiVersion: "1",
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
