using System;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestIndexProviderOrchestrator
{
    private readonly QuestIndexProvider _owner;
    private readonly QuestIndexPersistenceService _persistence;

    public QuestIndexProviderOrchestrator(QuestIndexProvider owner, QuestIndexPersistenceService persistence)
    {
        _owner = owner;
        _persistence = persistence;
    }

    public void RebuildAndPersist(string trigger)
    {
        try
        {
            if (string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase))
            {
                _owner._logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (manual).");
            }

            var index = GetOrBuild(forceRebuild: true, trigger: trigger);
            if (index.Quests.Count == 0)
            {
                _owner._logger.Error("[Nyx''s Quest Tracker] Quest index rebuild produced zero quests. DB may not be ready; rebuild aborted.");
                _owner._runtimeState.MarkNotStarted();
                return;
            }

            _persistence.PersistIndex(index, "Rebuild");
            _owner._runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            _owner._logger.Error($"[Nyx''s Quest Tracker] Quest index rebuild failed: {ex}");
            _owner._runtimeState.MarkFailed(ex.ToString());
        }
    }

    public void WarmAndPersistOnStartup()
    {
        _owner._runtimeState.MarkBuildStarted();

        if (!_owner._runtimeState.TryMarkStartupWarmCompleted())
        {
            _owner._runtimeState.MarkReady();
            return;
        }

        try
        {
            if (_owner._runtimeState.ShouldLogStartupRebuildWarning() && !_persistence.SnapshotPresent())
            {
                _owner._logger.Warning("[Nyx''s Quest Tracker] Quest index snapshot not found on disk; a full rebuild will run (async).");
            }

            var index = GetOrBuild(forceRebuild: false, trigger: "startup");
            if (index.Quests.Count == 0)
            {
                if (_owner._runtimeState.ShouldLogDbNotReady())
                {
                    _owner._logger.Info("[Nyx''s Quest Tracker] Startup warm skipped: DB not ready yet. Will retry when invoked later (e.g., PostDBModLoader).");
                }

                _owner._runtimeState.MarkNotStarted();
                _owner._runtimeState.ResetStartupWarmCompleted();
                return;
            }

            _persistence.PersistIndex(index, "Startup warm");
            _owner._runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            _owner._logger.Error($"[Nyx''s Quest Tracker] Startup index warm/persist failed: {ex}");
            _owner._runtimeState.MarkFailed(ex.ToString());
            _owner._runtimeState.ResetStartupWarmCompleted();
        }
    }

    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {
        var filterSignature = _owner.GetCurrentFilterSignature();

        if (!forceRebuild && _owner._runtimeState.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
            return cachedIndex;
        }

        if (!forceRebuild && _owner._runtimeState.HasCachedIndexForDifferentFilter(filterSignature))
        {
            forceRebuild = true;
            trigger = string.IsNullOrWhiteSpace(trigger) ? "filter_changed" : trigger;
        }

        lock (_owner._runtimeState.Gate)
        {
            if (!forceRebuild && _owner._runtimeState.TryGetCachedIndex(filterSignature, out cachedIndex))
            {
                return cachedIndex;
            }

            if (forceRebuild)
            {
                _owner._logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (forceRebuild=true).");
            }

            var cachePresentBeforeBuild = _owner._runtimeState.HasCachedIndex;
            var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");
            var buildResult = _owner._questIndexBuilder.Build(new QuestIndexBuildContext(QuestIndexProvider.CurrentApiVersion, QuestIndexProvider.MaxValidQuestLevel));
            var dto = buildResult.Dto;
            var unknownConditionTypes = buildResult.UnknownConditionTypes;
            var success = buildResult.Success;
            var contentHash = buildResult.ContentHash;

            if (_owner._runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
            {
                dto = cachedIndex;
            }

            if (success)
            {
                _owner._runtimeState.StoreSuccessfulBuild(dto, contentHash, filterSignature, buildResult.ConditionDiagnostics, buildResult.MinLevelDiagnostics);
            }

            var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
            var unknownTop = unknownConditionTypes.Count == 0
                ? "none"
                : string.Join(", ", unknownConditionTypes.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}={kv.Value}"));

            _owner._logger.Info(
                $"[Nyx''s Quest Tracker] Quest index build {(success ? "succeeded" : "failed")} " +
                $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, quests={dto.Stats.QuestCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

            return dto;
        }
    }
}
