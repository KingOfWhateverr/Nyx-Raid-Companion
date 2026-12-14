using System;
using System.Diagnostics;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Indexing;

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
        return _taskIndexBuilder.GetCurrentFilterSignature(selectedSide);
    }

    internal TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger, SelectedPmcProfileResult? selected)
    {
        var selectedSide = _taskIndexBuilder.GetSelectedProfileSideToken(selected);
        var filterSignature = _taskIndexBuilder.GetCurrentFilterSignature(selectedSide);

        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
            _runtimeState.MarkReadyIfNotReady();
            return cachedIndex;
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out cachedIndex))
            {
                _runtimeState.MarkReadyIfNotReady();
                return cachedIndex;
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

            _runtimeState.MarkBuildStarted();

            try
            {
                var cachePresentBeforeBuild = _runtimeState.HasCachedIndex;
                var rebuildReason = forceRebuild
                    ? "Forced"
                    : (hadDifferentFilterCached ? "FilterMiss" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing"));
                var buildResult = _taskIndexBuilder.Build(
                    new TaskIndexBuildContext(TaskIndexProvider.CurrentApiVersion, TaskIndexProvider.MaxValidTaskLevel),
                    selectedSide);
                var dto = buildResult.Dto;
                var unknownConditionTypes = buildResult.UnknownConditionTypes;
                var success = buildResult.Success;
                var contentHash = buildResult.ContentHash;

                if (!forceRebuild && _runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
                {
                    dto = cachedIndex;
                }

                if (success)
                {
                    if (forceRebuild)
                    {
                        _runtimeState.InvalidateCache();
                    }

                    _runtimeState.StoreSuccessfulBuild(dto, contentHash, filterSignature);
                    _runtimeState.MarkReady();
                }
                else
                {
                    _runtimeState.MarkFailed("Task index build returned an unsuccessful result.");
                }

                var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
                var unknownTop = unknownConditionTypes.Count == 0
                    ? "none"
                    : string.Join(", ", unknownConditionTypes.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}={kv.Value}"));

                _logger.Info(
                    $"{NyxRaidCompanionMod.LogPrefix} Task index build {(success ? "succeeded" : "failed")} " +
                    $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, tasks={dto.Stats.TaskCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

                return dto;
            }
            catch (Exception ex)
            {
                _runtimeState.MarkFailed(ex.ToString());
                throw;
            }
        }
    }

    internal bool TryPrewarmTree()
    {
        if (_treeBuilder is null || _runtimeState.CachedIndex is not { } index)
        {
            return false;
        }

        var filterSignature = _runtimeState.CachedFilterSignature ?? string.Empty;
        GetOrBuildTreeForIndex(filterSignature, index, forceRebuild: false);
        return true;
    }

    public TaskTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => GetOrBuildTree(selected: null, forceRebuild);

    internal TaskTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult? selected, bool forceRebuild = false)
    {
        if (_treeBuilder is null && !forceRebuild && _runtimeState.CachedTree is { } preseededTree)
        {
            _runtimeState.MarkReadyIfNotReady();
            return preseededTree;
        }

        var filterSignature = GetFilterSignature(selected);
        if (!forceRebuild && _runtimeState.TryGetCachedTreeForFilter(filterSignature, out var cachedTree))
        {
            _runtimeState.MarkReadyIfNotReady();
            return cachedTree;
        }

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
            if ((_runtimeState.TryGetCachedIndex(filterSignature, out var currentForFilter)
                    && ReferenceEquals(index, currentForFilter))
                || ReferenceEquals(index, _runtimeState.CachedIndex))
            {
                _runtimeState.StoreTree(filterSignature, index.IndexVersion, tree);
            }

            return tree;
        }
    }
}
