using System;
using System.Diagnostics;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexBuildPipeline
{
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexBuilder _questIndexBuilder;
    private readonly QuestIndexTreeBuilder _treeBuilder;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public QuestIndexBuildPipeline(
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuilder questIndexBuilder,
        QuestIndexTreeBuilder treeBuilder,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        _runtimeState = runtimeState;
        _questIndexBuilder = questIndexBuilder;
        _treeBuilder = treeBuilder;
        _logger = logger;
    }

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild = false)
    {
        return GetOrBuild(forceRebuild, trigger: null);
    }

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        return GetOrBuild(forceRebuild, trigger, selected: null);
    }

    private QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger, SelectedPmcProfileResult? selected)
    {
        var selectedSide = _questIndexBuilder.GetSelectedProfileSideToken(selected);
        var filterSignature = _questIndexBuilder.GetCurrentFilterSignature(selectedSide);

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
                _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Quest index rebuild requested (forceRebuild=true).");
            }

            _runtimeState.MarkBuildStarted();

            try
            {
                var cachePresentBeforeBuild = _runtimeState.HasCachedIndex;
                var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");
                var buildResult = _questIndexBuilder.Build(
                    new QuestIndexBuildContext(QuestIndexProvider.CurrentApiVersion, QuestIndexProvider.MaxValidQuestLevel),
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
                    _runtimeState.MarkFailed("Quest index build returned an unsuccessful result.");
                }

                var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
                var unknownTop = unknownConditionTypes.Count == 0
                    ? "none"
                    : string.Join(", ", unknownConditionTypes.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}={kv.Value}"));

                _logger.Info(
                    $"{NyxRaidCompanionMod.LogPrefix} Quest index build {(success ? "succeeded" : "failed")} " +
                    $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, quests={dto.Stats.QuestCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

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

    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
        => GetOrBuildTree(GetOrBuild(forceRebuild), forceRebuild);

    internal QuestTreeIndexResponseDto GetOrBuildTree(SelectedPmcProfileResult selected)
        => GetOrBuildTree(GetOrBuild(forceRebuild: false, trigger: null, selected), forceRebuild: false);

    private QuestTreeIndexResponseDto GetOrBuildTree(QuestIndexResponseDto index, bool forceRebuild)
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
