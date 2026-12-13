using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public sealed class TaskIndexProvider : IOnLoad
{
    internal const string CurrentApiVersion = RaidBoardVersions.ApiVersion;

    // Escape from Tarkov currently caps PMC level at 79. Any extracted task level above this is treated as invalid.
    internal const int MaxValidTaskLevel = 79;

    internal readonly TaskIndexRuntimeState _runtimeState;
    internal readonly TaskIndexBuildPipeline _buildPipeline;
    internal readonly TaskIndexWarmupService _warmupService;

    public sealed record IndexBuildStateSnapshot(
        string State,
        string? StartedUtc,
        string? CompletedUtc,
        string? LastError);

    public TaskIndexProvider(
        TaskIndexRuntimeState runtimeState,
        TaskIndexBuildPipeline buildPipeline,
        TaskIndexWarmupService warmupService)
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
    {
        var kicked = _warmupService.TryKickoffRebuildAsync(trigger);
        if (kicked)
        {
            InvalidateDependentStaticCaches();
        }

        return kicked;
    }

    public void KickoffStartupWarmAsync()
        => _warmupService.KickoffStartupWarmAsync();

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        KickoffStartupWarmAsync();
        return Task.CompletedTask;
    }

    internal TaskTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult selected)
    {
        var beforeVersion = _runtimeState.CachedIndex?.IndexVersion;
        var tree = _buildPipeline.GetOrBuildTree(selected);
        if (!string.Equals(tree.IndexVersion, beforeVersion, StringComparison.Ordinal))
        {
            InvalidateDependentStaticCaches();
        }

        return tree;
    }

    public TaskTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        var beforeVersion = _runtimeState.CachedIndex?.IndexVersion;
        if (forceRebuild)
        {
            InvalidateDependentStaticCaches();
        }

        var tree = _buildPipeline.GetOrBuildTree(forceRebuild);
        if (forceRebuild || !string.Equals(tree.IndexVersion, beforeVersion, StringComparison.Ordinal))
        {
            InvalidateDependentStaticCaches();
        }

        return tree;
    }

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild = false)
        => GetOrBuild(forceRebuild, trigger: null);

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        var beforeVersion = _runtimeState.CachedIndex?.IndexVersion;
        if (forceRebuild)
        {
            InvalidateDependentStaticCaches();
        }

        var index = _buildPipeline.GetOrBuild(forceRebuild, trigger);
        if (forceRebuild || !string.Equals(index.IndexVersion, beforeVersion, StringComparison.Ordinal))
        {
            InvalidateDependentStaticCaches();
        }

        return index;
    }

    public bool TryGetCached([NotNullWhen(true)] out TaskIndexResponseDto? cached)
    {
        cached = _runtimeState.CachedIndex;
        return cached is not null;
    }

    public bool TryGetCachedTree([NotNullWhen(true)] out TaskTreeIndexResponseDto? cachedTree)
    {
        cachedTree = _runtimeState.CachedTree;
        return cachedTree is not null;
    }

    internal bool IsIndexCompatibleWithSide(string? activeSide)
    {
        var signature = _runtimeState.CachedFilterSignature;
        if (string.IsNullOrWhiteSpace(signature))
        {
            return true;
        }

        string? cachedSide = null;
        foreach (var part in signature.Split('|'))
        {
            if (part.StartsWith("side=", StringComparison.OrdinalIgnoreCase))
            {
                cachedSide = part["side=".Length..].Trim();
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(cachedSide)
            || string.Equals(cachedSide, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedSide = NormalizeSideToken(activeSide);
        return string.Equals(cachedSide, normalizedSide, StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeSideToken(string? side)
    {
        if (string.Equals(side, "Usec", StringComparison.OrdinalIgnoreCase))
        {
            return "usec";
        }

        if (string.Equals(side, "Bear", StringComparison.OrdinalIgnoreCase))
        {
            return "bear";
        }

        return "any";
    }

    internal static void InvalidateDependentStaticCaches()
    {
        RaidBoardUiMetadataHelper.InvalidateCache();
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        ProfileRequiredItemInventorySnapshotProvider.InvalidateStaticCache();
    }
}
