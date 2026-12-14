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

    internal TaskTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult? selected, bool forceRebuild = false)
    {
        var filterSignature = _buildPipeline.GetFilterSignature(selected);
        string? beforeVersion = null;
        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var beforeIndex))
        {
            beforeVersion = beforeIndex.IndexVersion;
        }

        if (forceRebuild)
        {
            InvalidateDependentStaticCaches();
        }

        var tree = _buildPipeline.GetOrBuildTree(selected, forceRebuild);
        if (forceRebuild || !string.Equals(tree.IndexVersion, beforeVersion, StringComparison.Ordinal))
        {
            InvalidateDependentStaticCaches();
        }

        return tree;
    }

    public TaskTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => GetOrBuildTree(selected: null, forceRebuild);

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild = false)
        => GetOrBuild(forceRebuild, trigger: null);

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
        => GetOrBuild(selected: null, forceRebuild, trigger);

    internal TaskIndexResponseDto GetOrBuild(
        SelectedPmcProfileResult? selected,
        bool forceRebuild = false,
        string? trigger = null)
    {
        var filterSignature = _buildPipeline.GetFilterSignature(selected);
        string? beforeVersion = null;
        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var beforeIndex))
        {
            beforeVersion = beforeIndex.IndexVersion;
        }

        if (forceRebuild)
        {
            InvalidateDependentStaticCaches();
        }

        var index = _buildPipeline.GetOrBuild(forceRebuild, trigger, selected);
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

    internal bool IsIndexCompatibleWithProfile(SelectedPmcProfileResult? profile)
        => IsIndexCompatibleWithSide(TaskIndexBuilder.GetProfileFilterToken(profile));

    internal bool IsIndexCompatibleWithSide(string? activeSide)
    {
        var signature = _runtimeState.CachedFilterSignature;
        if (string.IsNullOrWhiteSpace(signature))
        {
            return true;
        }

        TryParseCachedProfileFilter(signature, out var cachedSide, out var cachedEdition);

        var cachedSideIsUnfiltered = string.IsNullOrWhiteSpace(cachedSide)
            || string.Equals(cachedSide, "any", StringComparison.OrdinalIgnoreCase);
        if (cachedSideIsUnfiltered && string.IsNullOrWhiteSpace(cachedEdition))
        {
            return true;
        }

        var (normalizedSide, normalizedEdition) = ParseProfileFilterToken(activeSide);
        if (!cachedSideIsUnfiltered
            && !string.Equals(cachedSide, normalizedSide, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(
            cachedEdition ?? string.Empty,
            normalizedEdition ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
    }

    internal static (string Side, string? Edition) ParseProfileFilterToken(string? profileFilterToken)
    {
        if (string.IsNullOrWhiteSpace(profileFilterToken))
        {
            return ("any", null);
        }

        var parts = profileFilterToken.Split('|', 2);
        var normalizedSide = NormalizeSideToken(parts[0].Trim());
        var normalizedEdition = parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1])
            ? parts[1].Trim().ToLowerInvariant()
            : null;
        return (normalizedSide, normalizedEdition);
    }

    private static void TryParseCachedProfileFilter(
        string signature,
        out string? cachedSide,
        out string? cachedEdition)
    {
        cachedSide = null;
        cachedEdition = null;

        var parts = signature.Split('|');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i].Trim();
            if (part.StartsWith("side=", StringComparison.OrdinalIgnoreCase))
            {
                cachedSide = part["side=".Length..].Trim();
                if (i + 1 < parts.Length)
                {
                    var next = parts[i + 1].Trim();
                    if (next.Length > 0 && !next.Contains('=', StringComparison.Ordinal))
                    {
                        cachedEdition = next;
                    }
                }
            }
            else if (part.StartsWith("edition=", StringComparison.OrdinalIgnoreCase))
            {
                cachedEdition = part["edition=".Length..].Trim();
            }
        }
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
