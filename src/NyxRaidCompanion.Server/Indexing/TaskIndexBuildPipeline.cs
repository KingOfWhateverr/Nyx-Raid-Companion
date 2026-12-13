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
        return GetOrBuild(forceRebuild, trigger: null);
    }

    public TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        return GetOrBuild(forceRebuild, trigger, selected: null);
    }

    private TaskIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger, SelectedPmcProfileResult? selected)
    {
        var selectedSide = _taskIndexBuilder.GetSelectedProfileSideToken(selected);
        var filterSignature = _taskIndexBuilder.GetCurrentFilterSignature(selectedSide);

        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
            _runtimeState.MarkReadyIfNotReady();
            return cachedIndex;
        }

        if (!forceRebuild && _runtimeState.HasCachedIndexForDifferentFilter(filterSignature))
        {
            forceRebuild = true;
            trigger = string.IsNullOrWhiteSpace(trigger) ? "filter_changed" : trigger;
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

            _runtimeState.MarkBuildStarted();

            try
            {
                var cachePresentBeforeBuild = _runtimeState.HasCachedIndex;
                var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");
                var buildResult = _taskIndexBuilder.Build(
                    new TaskIndexBuildContext(TaskIndexProvider.CurrentApiVersion, TaskIndexProvider.MaxValidTaskLevel),
                    selectedSide);
                var dto = buildResult.Dto;
                var unknownConditionTypes = buildResult.UnknownConditionTypes;
                var success = buildResult.Success;
                var contentHash = buildResult.ContentHash;

                if (_runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
                {
                    dto = cachedIndex;
                }

                if (success)
                {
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

        GetOrBuildTree(index, forceRebuild: false);
        return true;
    }

    public TaskTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => GetOrBuildTree(GetOrBuild(forceRebuild), forceRebuild);

    internal TaskTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult selected)
        => GetOrBuildTree(GetOrBuild(forceRebuild: false, trigger: null, selected), forceRebuild: false);

    private TaskTreeIndexResponseDto GetOrBuildTree(TaskIndexResponseDto index, bool forceRebuild)
    {
        if (!forceRebuild && _runtimeState.TryGetCachedTree(index.IndexVersion, out var cachedTree))
        {
            return cachedTree;
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _runtimeState.TryGetCachedTree(index.IndexVersion, out cachedTree))
            {
                return cachedTree;
            }

            var sw = Stopwatch.StartNew();
            var tree = _treeBuilder.BuildTreeFromIndex(index, index.BuildDurationMs);
            tree = tree with { BuildDurationMs = index.BuildDurationMs + sw.ElapsedMilliseconds };

            // A concurrent rebuild can replace the index between the lookup and taking the gate.
            if (ReferenceEquals(index, _runtimeState.CachedIndex))
            {
                _runtimeState.StoreTree(tree, index.IndexVersion);
            }

            return tree;
        }
    }
}
