using System;
using System.Threading.Tasks;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class TaskIndexWarmupService
{
    private readonly TaskIndexRuntimeState _runtimeState;
    private readonly TaskIndexBuildPipeline _buildPipeline;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly HttpConfig? _httpConfig;
    private readonly object _queueGate = new();
    private Task? _backgroundWork;
    // Keep only the latest trigger during a build so a burst queues at most one follow-up build.
    private string? _rebuildPending;
    private readonly Status.RaidBoardSnapshotCache? _snapshotCache;

    public TaskIndexWarmupService(
        TaskIndexRuntimeState runtimeState,
        TaskIndexBuildPipeline buildPipeline,
        ISptLogger<NyxRaidCompanionMod> logger,
        HttpConfig? httpConfig = null,
        Status.RaidBoardSnapshotCache? snapshotCache = null)
    {
        _runtimeState = runtimeState;
        _buildPipeline = buildPipeline;
        _logger = logger;
        _httpConfig = httpConfig;
        _snapshotCache = snapshotCache;
    }

    public bool TryKickoffRebuildAsync(string trigger)
    {
        lock (_queueGate)
        {
            if (_backgroundWork is { IsCompleted: false })
            {
                _rebuildPending = trigger;
                return false;
            }

            return TryStartBackgroundWork(
                blockIfReady: false,
                trigger,
                operationId => () => Rebuild(trigger, operationId));
        }
    }

    public void KickoffStartupWarmAsync()
    {
        TryStartBackgroundWork(
            blockIfReady: true,
            trigger: "startup",
            operationId => () => WarmOnStartup(operationId));
    }

    internal bool TryStartBackgroundWork(
        bool blockIfReady,
        string trigger,
        Func<long, Action> createWork)
    {
        ArgumentNullException.ThrowIfNull(createWork);

        lock (_queueGate)
        {
            if (_backgroundWork is { IsCompleted: false })
            {
                return false;
            }

            if (!_runtimeState.TryBeginBuild(blockIfReady, out var operationId))
            {
                return false;
            }

            try
            {
                return TryQueueBackgroundWork(createWork(operationId), trigger, operationId);
            }
            catch (Exception ex)
            {
                _runtimeState.TryMarkFailed(operationId, ex.ToString());
                LogErrorNoThrow($"{NyxRaidCompanionMod.LogPrefix} Unable to create index work (trigger={trigger}): {ex}");
                return false;
            }
        }
    }

    internal Task CurrentBackgroundWork
    {
        get
        {
            lock (_queueGate)
            {
                return _backgroundWork ?? Task.CompletedTask;
            }
        }
    }

    private void WarmOnStartup(long operationId)
    {
        if (!_runtimeState.TryMarkStartupWarmCompleted())
        {
            if (_runtimeState.GetBuildStateSnapshot().State != TaskIndexRuntimeState.BuildState.Failed
                && _runtimeState.HasCachedIndex)
            {
                _runtimeState.TryMarkReady(operationId);
            }

            return;
        }

        try
        {
            if (_runtimeState.ShouldLogStartupRebuildWarning() && !_runtimeState.HasCachedIndex)
            {
                _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Task index will build in the background.");
            }

            var (index, outcome) = _buildPipeline.GetOrBuildWithOutcome(forceRebuild: false, trigger: "startup", selected: null);
            if (outcome == ColdIndexOutcome.DbNotReady)
            {
                if (_runtimeState.ShouldLogDbNotReady())
                {
                    _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Startup warm skipped: DB not ready yet. Will retry when invoked later (e.g., PostDBModLoader).");
                }

                _runtimeState.TryMarkNotStarted(operationId);
                _runtimeState.ResetStartupWarmCompleted();
                return;
            }

            if (outcome == ColdIndexOutcome.BuildFailed)
            {
                _runtimeState.ResetStartupWarmCompleted();
                return;
            }

            if (_runtimeState.GetBuildStateSnapshot().State != TaskIndexRuntimeState.BuildState.Failed
                && _runtimeState.HasCachedIndex)
            {
                _buildPipeline.TryPrewarmTree();
                _runtimeState.TryMarkReady(operationId);
                if (_runtimeState.GetBuildStateSnapshot().State == TaskIndexRuntimeState.BuildState.Ready)
                {
                    var readyUrl = FormatReadyRaidBoardUrl(_httpConfig);
                    _logger.Info(
                        $"{NyxRaidCompanionMod.LogPrefix} v{NyxRaidCompanionBuildInfo.ModVersion} ready ({index.Stats.TaskCount} tasks in {index.BuildDurationMs} ms) — Raid Board: {readyUrl}");
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorNoThrow($"{NyxRaidCompanionMod.LogPrefix} Startup index warm failed: {ex}");
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
            _runtimeState.ResetStartupWarmCompleted();
        }
    }

    private void Rebuild(string trigger, long operationId)
    {
        try
        {
            if (string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Task index rebuild requested (manual).");
            }

            var (_, outcome) = _buildPipeline.GetOrBuildWithOutcome(forceRebuild: true, trigger: trigger, selected: null);
            if (outcome == ColdIndexOutcome.DbNotReady)
            {
                _logger.Error($"{NyxRaidCompanionMod.LogPrefix} Task index rebuild produced zero tasks. DB may not be ready; rebuild aborted.");
                if (!_runtimeState.HasCachedIndex)
                {
                    _runtimeState.TryMarkNotStarted(operationId);
                }
                else
                {
                    _runtimeState.TryMarkReady(operationId);
                }

                return;
            }

            if (outcome == ColdIndexOutcome.BuildFailed)
            {
                return;
            }

            if (_runtimeState.GetBuildStateSnapshot().State != TaskIndexRuntimeState.BuildState.Failed
                && _runtimeState.HasCachedIndex)
            {
                TaskIndexProvider.InvalidateDependentStaticCaches();
                _snapshotCache?.Clear();
                _buildPipeline.TryPrewarmTree();
                _runtimeState.TryMarkReady(operationId);
            }
        }
        catch (Exception ex)
        {
            LogErrorNoThrow($"{NyxRaidCompanionMod.LogPrefix} Task index rebuild failed: {ex}");
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
        }
    }

    private bool TryQueueBackgroundWork(Action work, string trigger, long operationId)
    {
        try
        {
            var task = Task.Run(() =>
            {
                try
                {
                    work();
                }
                finally
                {
                    lock (_queueGate)
                    {
                        _backgroundWork = null;
                        if (_rebuildPending is { } pending)
                        {
                            _rebuildPending = null;
                            TryKickoffRebuildAsync(pending);
                        }
                    }
                }
            });
            System.Threading.Volatile.Write(ref _backgroundWork, task);
            return true;
        }
        catch (Exception ex)
        {
            _runtimeState.TryMarkFailed(operationId, ex.ToString());
            LogErrorNoThrow($"{NyxRaidCompanionMod.LogPrefix} Unable to queue index work (trigger={trigger}): {ex}");
            return false;
        }
    }

    internal static string FormatReadyRaidBoardUrl(HttpConfig? httpConfig)
    {
        var rawIp = !string.IsNullOrWhiteSpace(httpConfig?.BackendIp)
            ? httpConfig.BackendIp.Trim()
            : httpConfig?.Ip?.Trim();
        var port = httpConfig?.BackendPort is > 0
            ? httpConfig.BackendPort
            : (httpConfig?.Port is > 0 ? httpConfig.Port : 6969);

        if (string.IsNullOrWhiteSpace(rawIp)
            || string.Equals(rawIp, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawIp, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return $"https://127.0.0.1:{port}{RaidBoardRoutes.UiRoot}";
        }

        if (string.Equals(rawIp, "0.0.0.0", StringComparison.Ordinal)
            || string.Equals(rawIp, "::", StringComparison.Ordinal)
            || string.Equals(rawIp, "[::]", StringComparison.Ordinal))
        {
            return $"https://127.0.0.1:{port}{RaidBoardRoutes.UiRoot} (LAN enabled on port {port})";
        }

        if (string.Equals(rawIp, "::1", StringComparison.Ordinal)
            || string.Equals(rawIp, "[::1]", StringComparison.Ordinal))
        {
            return $"https://[::1]:{port}{RaidBoardRoutes.UiRoot}";
        }

        var host = rawIp.Contains(':', StringComparison.Ordinal) && !rawIp.StartsWith('[')
            ? $"[{rawIp}]"
            : rawIp;
        return $"https://{host}:{port}{RaidBoardRoutes.UiRoot} (LAN enabled)";
    }

    private void LogErrorNoThrow(string message)
    {
        try
        {
            _logger.Error(message);
        }
        catch
        {
            // Background-work containment must not depend on logging availability.
        }
    }
}
