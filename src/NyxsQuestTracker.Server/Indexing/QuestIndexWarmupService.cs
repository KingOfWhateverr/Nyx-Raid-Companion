using System;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexWarmupService
{
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexBuildPipeline _buildPipeline;
    private readonly QuestIndexBuildCache _buildCache;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private Task? _backgroundWork;

    public QuestIndexWarmupService(
        QuestIndexRuntimeState runtimeState,
        QuestIndexBuildPipeline buildPipeline,
        QuestIndexBuildCache buildCache,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _runtimeState = runtimeState;
        _buildPipeline = buildPipeline;
        _buildCache = buildCache;
        _logger = logger;
    }

    public bool TryKickoffRebuildAsync(string trigger)
    {
        if (!_runtimeState.TryBeginBuild(blockIfReady: false, out var operationId))
        {
            return false;
        }

        return TryQueueBackgroundWork(() => RebuildAndPersist(trigger, operationId), trigger, operationId);
    }

    public void KickoffStartupWarmAsync()
    {
        if (!_runtimeState.TryBeginBuild(blockIfReady: true, out var operationId))
        {
            return;
        }

        TryQueueBackgroundWork(() => WarmAndPersistOnStartup(operationId), "startup", operationId);
    }

    internal Task CurrentBackgroundWork => System.Threading.Volatile.Read(ref _backgroundWork) ?? Task.CompletedTask;

    private void WarmAndPersistOnStartup(long operationId)
    {
        if (!_runtimeState.TryMarkStartupWarmCompleted())
        {
            _runtimeState.TryMarkReady(operationId);
            return;
        }

        try
        {
            if (_runtimeState.ShouldLogStartupRebuildWarning() && !_buildCache.SnapshotPresent())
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

                _runtimeState.TryMarkNotStarted(operationId);
                _runtimeState.ResetStartupWarmCompleted();
                return;
            }

            _buildCache.PersistIndex(index, "Startup warm");
            _runtimeState.TryMarkReady(operationId);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Startup index warm/persist failed: {ex}");
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
            _runtimeState.ResetStartupWarmCompleted();
        }
    }

    private void RebuildAndPersist(string trigger, long operationId)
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
                _runtimeState.TryMarkNotStarted(operationId);
                return;
            }

            _buildCache.PersistIndex(index, "Rebuild");
            _runtimeState.TryMarkReady(operationId);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Quest index rebuild failed: {ex}");
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
        }
    }

    private bool TryQueueBackgroundWork(Action work, string trigger, long operationId)
    {
        try
        {
            var task = Task.Run(work);
            System.Threading.Volatile.Write(ref _backgroundWork, task);
            return true;
        }
        catch (Exception ex)
        {
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
            _logger.Error($"[Nyx''s Quest Tracker] Unable to queue index work (trigger={trigger}): {ex}");
            return false;
        }
    }
}
