using System;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable]
public sealed class QuestIndexWarmupService
{
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexBuildPipeline _buildPipeline;
    private readonly QuestIndexCacheService _cacheService;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestIndexWarmupService(
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuildPipeline buildPipeline,
        QuestIndexCacheService cacheService,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _runtimeState = runtimeState;
        _buildPipeline = buildPipeline;
        _cacheService = cacheService;
        _logger = logger;
    }

    public bool TryKickoffRebuildAsync(string trigger)
    {
        if (!_runtimeState.TryBeginBuild(blockIfReady: false))
        {
            return false;
        }

        Task.Run(() => RebuildAndPersist(trigger));
        return true;
    }

    public void KickoffStartupWarmAsync()
    {
        if (!_runtimeState.TryBeginBuild(blockIfReady: true))
        {
            return;
        }

        Task.Run(WarmAndPersistOnStartup);
    }

    public void WarmAndPersistOnStartup()
    {
        _runtimeState.MarkBuildStarted();

        if (!_runtimeState.TryMarkStartupWarmCompleted())
        {
            _runtimeState.MarkReady();
            return;
        }

        try
        {
            if (_runtimeState.ShouldLogStartupRebuildWarning() && !_cacheService.SnapshotPresent())
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index snapshot not found on disk; a full rebuild will run (async).");
            }

            var index = _buildPipeline.GetOrBuild(forceRebuild: false, trigger: "startup");
            if (index.Quests.Count == 0)
            {
                if (_runtimeState.ShouldLogDbNotReady())
                {
                    _logger.Info("[Nyx''s Quest Tracker] Startup warm skipped: DB not ready yet. Will retry when invoked later (e.g., PostDBModLoader).");
                }

                _runtimeState.MarkNotStarted();
                _runtimeState.ResetStartupWarmCompleted();
                return;
            }

            _cacheService.PersistIndex(index, "Startup warm");
            _runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Startup index warm/persist failed: {ex}");
            _runtimeState.MarkFailed(ex.ToString());
            _runtimeState.ResetStartupWarmCompleted();
        }
    }

    private void RebuildAndPersist(string trigger)
    {
        try
        {
            if (string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (manual).");
            }

            var index = _buildPipeline.GetOrBuild(forceRebuild: true, trigger: trigger);
            if (index.Quests.Count == 0)
            {
                _logger.Error("[Nyx''s Quest Tracker] Quest index rebuild produced zero quests. DB may not be ready; rebuild aborted.");
                _runtimeState.MarkNotStarted();
                return;
            }

            _cacheService.PersistIndex(index, "Rebuild");
            _runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Quest index rebuild failed: {ex}");
            _runtimeState.MarkFailed(ex.ToString());
        }
    }
}
