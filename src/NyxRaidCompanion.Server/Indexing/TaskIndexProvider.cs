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

// Run late in PostLoad so database and quest mods can finish editing SPT tables before warmup reads them.
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 100_000)]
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

    public bool HasCachedIndex => _runtimeState.HasCachedIndex;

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

    internal ColdIndexOutcome TryResolveTreeForRequest(
        SelectedPmcProfileResult? selected,
        [NotNullWhen(true)] out TaskTreeIndexResponseDto? tree)
    {
        if (IsIndexBuildInProgress)
        {
            if (TryGetCachedTreeForProfile(selected, out tree))
            {
                return ColdIndexOutcome.Ready;
            }

            tree = null;
            return ColdIndexOutcome.DbNotReady;
        }

        if (_buildPipeline is null)
        {
            if (_runtimeState.TryGetAnyCachedTree(out tree))
            {
                _runtimeState.MarkReadyIfNotReady();
                return ColdIndexOutcome.Ready;
            }

            tree = null;
            return _runtimeState.GetBuildStateSnapshot().State == TaskIndexRuntimeState.BuildState.Failed
                ? ColdIndexOutcome.BuildFailed
                : ColdIndexOutcome.DbNotReady;
        }

        var hadCachedBefore = _runtimeState.HasCachedIndex;
        var filterSignature = _buildPipeline.GetFilterSignature(selected);
        string? beforeVersion = null;
        if (_runtimeState.TryGetCachedIndex(filterSignature, out var beforeIndex))
        {
            beforeVersion = beforeIndex.IndexVersion;
        }

        ColdIndexOutcome outcome;
        TaskTreeIndexResponseDto builtTree;
        try
        {
            outcome = _buildPipeline.TryGetOrBuildTree(selected, forceRebuild: false, out builtTree);
        }
        catch (Exception ex)
        {
            _runtimeState.MarkFailed(ex.ToString());
            tree = null;
            return ColdIndexOutcome.BuildFailed;
        }

        if (outcome != ColdIndexOutcome.Ready)
        {
            tree = null;
            return outcome;
        }

        // Only invalidate shared static caches on cold startup or when an existing cached signature's
        // version actually changed — not when a second co-op player warms their own (side, edition) tree.
        if ((!hadCachedBefore || beforeVersion is not null)
            && !string.Equals(builtTree.IndexVersion, beforeVersion, StringComparison.Ordinal))
        {
            InvalidateDependentStaticCaches();
        }

        tree = builtTree;
        return ColdIndexOutcome.Ready;
    }

    public bool TryGetCachedByVersion(
        string? indexVersion,
        [NotNullWhen(true)] out TaskIndexResponseDto? cachedIndex)
    {
        if (string.IsNullOrEmpty(indexVersion))
        {
            cachedIndex = null;
            return false;
        }

        if (_runtimeState.TryGetCachedIndexByContentHash(indexVersion, out var found))
        {
            cachedIndex = found;
            return true;
        }

        cachedIndex = null;
        return false;
    }

    internal bool TryGetCachedTreeForProfile(
        SelectedPmcProfileResult? selected,
        [NotNullWhen(true)] out TaskTreeIndexResponseDto? cachedTree)
    {
        if (_buildPipeline is null)
        {
            cachedTree = null;
            return false;
        }

        var filterSignature = _buildPipeline.GetFilterSignature(selected);
        if (_runtimeState.TryGetCachedTreeForFilter(filterSignature, out var found))
        {
            cachedTree = found;
            return true;
        }

        if (!_buildPipeline.HasTreeBuilder && _runtimeState.TryGetAnyCachedTree(out var fallback))
        {
            cachedTree = fallback;
            return true;
        }

        cachedTree = null;
        return false;
    }

    internal bool IsIndexCompatibleWithProfile(SelectedPmcProfileResult? profile)
        => IsIndexCompatibleWithSide(TaskIndexBuilder.GetProfileFilterToken(profile));

    internal bool IsIndexCompatibleWithSide(string? activeSide)
    {
        var signatures = _runtimeState.GetCachedFilterSignatures();
        if (signatures.Count == 0)
        {
            return true;
        }

        var (normalizedSide, normalizedEdition) = ParseProfileFilterToken(activeSide);
        foreach (var signature in signatures)
        {
            if (IsSignatureCompatible(signature, normalizedSide, normalizedEdition))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSignatureCompatible(
        string signature,
        string normalizedSide,
        string? normalizedEdition)
    {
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
