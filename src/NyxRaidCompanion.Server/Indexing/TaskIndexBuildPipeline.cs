using System;
using System.Diagnostics;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Indexing;

internal enum ColdIndexOutcome
{
    Ready = 0,
    DbNotReady = 1,
    BuildFailed = 2,
}

// Check the profile's filter signature, build the index on a miss, then reuse matching
// content or cache the new index. Tree requests build from that index only on a tree cache miss
// unless the caller forces a rebuild.
[Injectable(InjectionType.Singleton)]
public sealed class TaskIndexBuildPipeline
{
    private readonly TaskIndexRuntimeState _runtimeState;
    private readonly TaskIndexBuilder _taskIndexBuilder;
    private readonly TaskIndexTreeBuilder _treeBuilder;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public TaskIndexBuildPipeline(
        TaskIndexRuntimeState runtimeState,
        TaskIndexBuilder taskIndexBuilder,
        TaskIndexTreeBuilder treeBuilder,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        _runtimeState = runtimeState;
        _taskIndexBuilder = taskIndexBuilder;
        _treeBuilder = treeBuilder;
        _logger = logger;
    }

    internal bool HasTreeBuilder => _treeBuilder is not null;

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild = false)
    {
        return GetOrBuild(forceRebuild, trigger: null, selected: null);
    }

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        return GetOrBuild(forceRebuild, trigger, selected: null);
    }

    internal string GetFilterSignature(SelectedPmcProfileResult? selected = null)
    {
        var selectedSide = _taskIndexBuilder.GetSelectedProfileSideToken(selected);
        var selectedProfileId = selected?.ProfileId ?? _taskIndexBuilder.GetDefaultSelectedProfileId();
        return _taskIndexBuilder.GetCurrentFilterSignature(selectedSide, selectedProfileId);
    }

    internal TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger, SelectedPmcProfileResult? selected)
        => GetOrBuildWithOutcome(forceRebuild, trigger, selected).Dto;

    internal Func<bool, string?, (TaskIndexResponseDto, ColdIndexOutcome)>? BuildOverride { get; init; }

    internal (TaskIndexResponseDto Dto, ColdIndexOutcome Outcome) GetOrBuildWithOutcome(
        bool forceRebuild,
        string? trigger,
        SelectedPmcProfileResult? selected)
    {
        if (BuildOverride is { } build) return build(forceRebuild, trigger);

        var selectedSide = _taskIndexBuilder.GetSelectedProfileSideToken(selected);
        var selectedProfileId = selected?.ProfileId ?? _taskIndexBuilder.GetDefaultSelectedProfileId();
        var filterSignature = _taskIndexBuilder.GetCurrentFilterSignature(selectedSide, selectedProfileId);

        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
            _runtimeState.MarkReadyIfNotReady();
            return (cachedIndex, ColdIndexOutcome.Ready);
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out cachedIndex))
            {
                _runtimeState.MarkReadyIfNotReady();
                return (cachedIndex, ColdIndexOutcome.Ready);
            }

            if (forceRebuild)
            {
                _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Task index rebuild requested (forceRebuild=true).");
            }

            var hadDifferentFilterCached = !forceRebuild && _runtimeState.HasCachedIndexForDifferentFilter(filterSignature);
            if (hadDifferentFilterCached && string.IsNullOrWhiteSpace(trigger))
            {
                trigger = "filter_changed";
            }

            long localOperationId = 0;
            var startedLocalOperation = (forceRebuild || !hadDifferentFilterCached)
                && _runtimeState.TryMarkBuildStartedIfNotBuilding(out localOperationId);

            try
            {
                var cachePresentBeforeBuild = _runtimeState.HasCachedIndex;
                var rebuildReason = forceRebuild
                    ? "Forced"
                    : (hadDifferentFilterCached ? "FilterMiss" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing"));
                var buildResult = _taskIndexBuilder.Build(
                    new TaskIndexBuildContext(TaskIndexProvider.CurrentApiVersion, TaskIndexProvider.MaxValidTaskLevel),
                    selectedSide,
                    selectedProfileId,
                    invalidateSharedCatalogs: forceRebuild || !cachePresentBeforeBuild);
                var dto = buildResult.Dto;
                var unknownConditionTypes = buildResult.UnknownConditionTypes;
                var success = buildResult.Success;
                var contentHash = buildResult.ContentHash;
                ColdIndexOutcome outcome;

                if (success)
                {
                    if (!forceRebuild && _runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
                    {
                        dto = cachedIndex;
                    }

                    if (forceRebuild)
                    {
                        _runtimeState.InvalidateCache();
                    }

                    _runtimeState.StoreSuccessfulBuild(dto, contentHash, filterSignature);
                    if (startedLocalOperation)
                    {
                        _runtimeState.TryMarkReady(localOperationId);
                    }
                    else
                    {
                        _runtimeState.MarkReadyIfNotReady();
                    }

                    outcome = ColdIndexOutcome.Ready;
                }
                else if (IsDatabaseNotReady(dto))
                {
                    if (startedLocalOperation)
                    {
                        _runtimeState.TryMarkNotStarted(localOperationId);
                    }

                    outcome = ColdIndexOutcome.DbNotReady;
                }
                else
                {
                    if (startedLocalOperation || !_runtimeState.IsBuildInProgress)
                    {
                        _runtimeState.MarkFailed("Task index build returned an unsuccessful result.");
                    }

                    outcome = ColdIndexOutcome.BuildFailed;
                }

                var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
                var unknownTop = unknownConditionTypes.Count == 0
                    ? "none"
                    : string.Join(", ", unknownConditionTypes.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}={kv.Value}"));

                _logger.Info(
                    $"{NyxRaidCompanionMod.LogPrefix} Task index build {(success ? "succeeded" : (outcome == ColdIndexOutcome.DbNotReady ? "deferred (DB not ready)" : "failed"))} " +
                    $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, tasks={dto.Stats.TaskCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

                return (dto, outcome);
            }
            catch (Exception ex)
            {
                if (startedLocalOperation || !_runtimeState.IsBuildInProgress)
                {
                    _runtimeState.MarkFailed(ex.ToString());
                }

                throw;
            }
        }
    }

    private bool IsDatabaseNotReady(TaskIndexResponseDto dto)
    {
        if (dto.Tasks.Count > 0
            || _taskIndexBuilder._taskSourceReader is null
            || _taskIndexBuilder._taskConfig is null
            || _taskIndexBuilder._displayNameResolver is null
            || _taskIndexBuilder._taskAssortUnlockIndex is null
            || _taskIndexBuilder._taskServiceUnlockIndex is null
            || _taskIndexBuilder._taskProductionUnlockIndex is null)
        {
            return false;
        }

        try
        {
            _ = _taskIndexBuilder._taskConfig.GetOrLoad();
            return _taskIndexBuilder._taskSourceReader.TryReadTasksForIndexBuild().Count == 0;
        }
        catch
        {
            return false;
        }
    }

    internal bool TryPrewarmTree()
    {
        if (_treeBuilder is null
            || !_runtimeState.TryGetMostRecentCachedIndex(out var filterSignature, out var index))
        {
            return false;
        }

        GetOrBuildTreeForIndex(filterSignature, index, forceRebuild: false);
        return true;
    }

    public TaskTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => GetOrBuildTree(selected: null, forceRebuild);

    internal ColdIndexOutcome TryGetOrBuildTree(
        SelectedPmcProfileResult? selected,
        bool forceRebuild,
        out TaskTreeIndexResponseDto tree)
    {
        var filterSignature = GetFilterSignature(selected);
        if (!forceRebuild && _runtimeState.TryGetCachedTreeForFilter(filterSignature, out var cachedTree))
        {
            _runtimeState.MarkReadyIfNotReady();
            tree = cachedTree;
            return ColdIndexOutcome.Ready;
        }

        if (_treeBuilder is null && !forceRebuild && _runtimeState.TryGetAnyCachedTree(out var preseededTree))
        {
            _runtimeState.MarkReadyIfNotReady();
            tree = preseededTree;
            return ColdIndexOutcome.Ready;
        }

        var (index, outcome) = GetOrBuildWithOutcome(forceRebuild, trigger: null, selected);
        if (outcome != ColdIndexOutcome.Ready)
        {
            tree = null!;
            return outcome;
        }

        tree = GetOrBuildTreeForIndex(filterSignature, index, forceRebuild);
        return ColdIndexOutcome.Ready;
    }

    internal TaskTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult? selected, bool forceRebuild = false)
    {
        if (TryGetOrBuildTree(selected, forceRebuild, out var tree) == ColdIndexOutcome.Ready)
        {
            return tree;
        }

        var filterSignature = GetFilterSignature(selected);
        var index = GetOrBuild(forceRebuild, trigger: null, selected);
        return GetOrBuildTreeForIndex(filterSignature, index, forceRebuild);
    }

    private TaskTreeIndexResponseDto GetOrBuildTreeForIndex(
        string filterSignature,
        TaskIndexResponseDto index,
        bool forceRebuild)
    {
        if (!forceRebuild && _runtimeState.TryGetCachedTreeForFilter(filterSignature, out var cachedTree))
        {
            return cachedTree;
        }

        if (!forceRebuild && _runtimeState.TryGetCachedTree(index.IndexVersion, out cachedTree))
        {
            _runtimeState.StoreTree(filterSignature, index.IndexVersion, cachedTree);
            return cachedTree;
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _runtimeState.TryGetCachedTreeForFilter(filterSignature, out cachedTree))
            {
                return cachedTree;
            }

            if (!forceRebuild && _runtimeState.TryGetCachedTree(index.IndexVersion, out cachedTree))
            {
                _runtimeState.StoreTree(filterSignature, index.IndexVersion, cachedTree);
                return cachedTree;
            }

            var sw = Stopwatch.StartNew();
            var tree = _treeBuilder.BuildTreeFromIndex(index, index.BuildDurationMs);
            tree = tree with { BuildDurationMs = index.BuildDurationMs + sw.ElapsedMilliseconds };

            // Store the built tree for this filter signature if its cached index was not concurrently replaced.
            if (_runtimeState.TryGetCachedIndex(filterSignature, out var currentForFilter)
                && ReferenceEquals(index, currentForFilter))
            {
                _runtimeState.StoreTree(filterSignature, index.IndexVersion, tree);
            }

            return tree;
        }
    }
}
