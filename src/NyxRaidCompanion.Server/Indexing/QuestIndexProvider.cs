using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public sealed class QuestIndexProvider : IOnLoad
{
    internal const string CurrentApiVersion = RaidBoardVersions.ApiVersion;

    // Escape from Tarkov currently caps PMC level at 79. Any extracted quest level above this is treated as invalid.
    internal const int MaxValidQuestLevel = 79;

    internal readonly QuestIndexRuntimeState _runtimeState;
    internal readonly QuestIndexBuildPipeline _buildPipeline;
    internal readonly QuestIndexWarmupService _warmupService;

    public sealed record IndexBuildStateSnapshot(
        string State,
        string? StartedUtc,
        string? CompletedUtc,
        string? LastError);

    public QuestIndexProvider(
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuildPipeline buildPipeline,
        QuestIndexWarmupService warmupService)
    {
        _runtimeState = runtimeState;
        _buildPipeline = buildPipeline;
        _warmupService = warmupService;
    }

    public IndexBuildStateSnapshot GetIndexBuildStateSnapshot()
    {
        var (state, startedTicks, completedTicks, lastError) = _runtimeState.GetBuildStateSnapshot();

        var started = startedTicks == 0 ? null : new DateTime(startedTicks, DateTimeKind.Utc).ToString("O");
        var completed = completedTicks == 0 ? null : new DateTime(completedTicks, DateTimeKind.Utc).ToString("O");

        return new IndexBuildStateSnapshot(state.ToString(), started, completed, lastError);
    }

    public bool IsIndexBuildInProgress => _runtimeState.IsBuildInProgress;

    internal Task CurrentBackgroundWork => _warmupService.CurrentBackgroundWork;

    public bool TryKickoffRebuildAsync(string trigger)
        => _warmupService.TryKickoffRebuildAsync(trigger);

    public void KickoffStartupWarmAsync()
        => _warmupService.KickoffStartupWarmAsync();

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        KickoffStartupWarmAsync();
        return Task.CompletedTask;
    }

    internal QuestTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult selected)
        => _buildPipeline.GetOrBuildTree(selected);

    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => _buildPipeline.GetOrBuildTree(forceRebuild);

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild = false)
        => _buildPipeline.GetOrBuild(forceRebuild);

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
        => _buildPipeline.GetOrBuild(forceRebuild, trigger);

    public bool TryGetCached([NotNullWhen(true)] out QuestIndexResponseDto? cached)
    {
        cached = _runtimeState.CachedIndex;
        return cached is not null;
    }

    public bool TryGetCachedTree([NotNullWhen(true)] out QuestTreeIndexResponseDto? cachedTree)
    {
        cachedTree = _runtimeState.CachedTree;
        return cachedTree is not null;
    }
}
