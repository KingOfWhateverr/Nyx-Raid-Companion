using System;
using System.Diagnostics;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable]
public sealed class QuestIndexBuildPipeline
{
    private readonly QuestIndexCacheService _cacheService;
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexBuilder _questIndexBuilder;
    private readonly QuestIndexTreeBuilder _treeBuilder;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestIndexBuildPipeline(
        QuestIndexCacheService cacheService,
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuilder questIndexBuilder,
        QuestIndexTreeBuilder treeBuilder,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _cacheService = cacheService;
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
        var filterSignature = _cacheService.GetCurrentFilterSignature();

        if (!forceRebuild && _cacheService.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
            return cachedIndex;
        }

        if (!forceRebuild && _cacheService.HasCachedIndexForDifferentFilter(filterSignature))
        {
            forceRebuild = true;
            trigger = string.IsNullOrWhiteSpace(trigger) ? "filter_changed" : trigger;
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _cacheService.TryGetCachedIndex(filterSignature, out cachedIndex))
            {
                return cachedIndex;
            }

            if (forceRebuild)
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (forceRebuild=true).");
            }

            var cachePresentBeforeBuild = _cacheService.HasCachedIndex;
            var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");
            var buildResult = _questIndexBuilder.Build(new QuestIndexBuildContext(QuestIndexProvider.CurrentApiVersion, QuestIndexProvider.MaxValidQuestLevel));
            var dto = buildResult.Dto;
            var unknownConditionTypes = buildResult.UnknownConditionTypes;
            var success = buildResult.Success;
            var contentHash = buildResult.ContentHash;

            if (_cacheService.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
            {
                dto = cachedIndex;
            }

            if (success)
            {
                _cacheService.StoreSuccessfulBuild(dto, contentHash, filterSignature, buildResult.ConditionDiagnostics, buildResult.MinLevelDiagnostics);
            }

            var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
            var unknownTop = unknownConditionTypes.Count == 0
                ? "none"
                : string.Join(", ", unknownConditionTypes.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}={kv.Value}"));

            _logger.Info(
                $"[Nyx''s Quest Tracker] Quest index build {(success ? "succeeded" : "failed")} " +
                $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, quests={dto.Stats.QuestCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

            return dto;
        }
    }

    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        var index = GetOrBuild(forceRebuild);

        if (!forceRebuild && _cacheService.TryGetCachedTree(index.IndexVersion, out var cachedTree))
        {
            return cachedTree;
        }

        lock (_runtimeState.Gate)
        {
            if (!forceRebuild && _cacheService.TryGetCachedTree(index.IndexVersion, out cachedTree))
            {
                return cachedTree;
            }

            var sw = Stopwatch.StartNew();
            var tree = _treeBuilder.BuildTreeFromIndex(index, sw.ElapsedMilliseconds);
            _cacheService.StoreTree(tree, index.IndexVersion);
            return tree;
        }
    }
}
