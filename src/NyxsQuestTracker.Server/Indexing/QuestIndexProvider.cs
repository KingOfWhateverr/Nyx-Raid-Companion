using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxsQuestTracker.Server.Indexing;

/// <summary>
/// Builds (and caches) the quest catalog + objective index.
/// <para>
/// Milestone 1: uses <see cref="QuestHelper.GetQuestsFromDb"/> as the source of truth.
/// Milestone 2: resolves maps and captures diagnostics.
/// </para>
/// </summary>
[Injectable]
public sealed partial class QuestIndexProvider
{
    private const string CurrentApiVersion = "1";
    private const string CurrentTreeApiVersion = "2";

    // Escape from Tarkov currently caps PMC level at 79. Any extracted quest level above this is treated as invalid.
    private const int MaxValidQuestLevel = 79;

    private readonly QuestHelper _questHelper;
    private readonly ObjectiveMapAssigner _objectiveMapAssigner;
    private readonly QuestZoneCatalogFileService _questZoneCatalogFile;
    private readonly EventQuestCatalogFileService _eventQuestCatalogFile;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;
    private readonly QuestVisibilityStore _questVisibility;
    private readonly SptQuestConfigProvider _questConfig;
    private readonly MapLocaleResolver _mapLocale;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly TraderQuestAssortUnlockIndex _questAssortUnlockIndex;

    // Quest-zone (TriggerWithId) disambiguation requires client-supplied data; no server-side overrides yet.
    private readonly JsonUtil _jsonUtil;


    // NOTE: SPT's DI can create multiple instances of an [Injectable] during runtime.
    // The quest index must be stable across HTTP requests, so we keep the cache static.
    private static readonly object s_gate = new();

    // Cache only successful builds. If a build fails early in startup, we will retry on next explicit rebuild.
    private static QuestIndexResponseDto? s_cached;
    private static string? s_cachedIndexContentHash;
    private static string? s_cachedFilterSignature;

    private static QuestTreeIndexResponseDto? s_cachedTree;
    private static string? s_cachedTreeContentHash;

    // Cached diagnostics for Milestone 2 debug endpoints.
    private static ConditionDiagnosticsResponseDto? s_cachedConditionDiagnostics;

    // Cached diagnostics for quest min-level extraction anomalies.
    private static MinLevelDiagnosticsResponseDto? s_cachedMinLevelDiagnostics;

    // Used to prevent repeated disk writes on startup if multiple lifecycle/capture points call warm.
    private static int s_startupWarmCompleted;

    // Logged once when WarmAndPersistOnStartup is invoked before the DB is hydrated (early startup/capture).
    private static int s_dbNotReadyLogged;

    private enum IndexBuildState
    {
        NotStarted = 0,
        Building = 1,
        Ready = 2,
        Failed = 3
    }

    private static int s_indexBuildState = (int)IndexBuildState.NotStarted;
    private static long s_indexBuildStartedUtcTicks;
    private static long s_indexBuildCompletedUtcTicks;
    private static string? s_indexBuildLastError;

    private static int s_startupRebuildWarningLogged;

    /// <summary>Stable snapshot of the index build state for diagnostics and UI polling.</summary>
    /// <param name="State">One of: NotStarted, Building, Ready, Failed.</param>
    /// <param name="StartedUtc">UTC start timestamp (ISO 8601) when available.</param>
    /// <param name="CompletedUtc">UTC completion timestamp (ISO 8601) when available.</param>
    /// <param name="LastError">Last error message when <paramref name="State"/> is Failed.</param>
    public sealed record IndexBuildStateSnapshot(
        string State,
        string? StartedUtc,
        string? CompletedUtc,
        string? LastError);

    /// <summary>Gets a snapshot of the current index build state.</summary>
    public IndexBuildStateSnapshot GetIndexBuildStateSnapshot()
    {
        var state = (IndexBuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
        var startedTicks = System.Threading.Volatile.Read(ref s_indexBuildStartedUtcTicks);
        var completedTicks = System.Threading.Volatile.Read(ref s_indexBuildCompletedUtcTicks);

        var started = startedTicks == 0 ? null : new DateTime(startedTicks, DateTimeKind.Utc).ToString("O");
        var completed = completedTicks == 0 ? null : new DateTime(completedTicks, DateTimeKind.Utc).ToString("O");

        var err = System.Threading.Volatile.Read(ref s_indexBuildLastError);
        return new IndexBuildStateSnapshot(state.ToString(), started, completed, err);
    }

    /// <summary>True when an index build is currently in progress.</summary>
    public bool IsIndexBuildInProgress =>
        (IndexBuildState)System.Threading.Volatile.Read(ref s_indexBuildState) == IndexBuildState.Building;

    /// <summary>
    /// Kicks off a rebuild of the quest index asynchronously.
    /// <para>
    /// This is intended for explicit user/admin actions (e.g., the Settings page rebuild button).
    /// It never blocks the server thread and is safe to call multiple times; if a build is already
    /// in progress, the request is ignored.
    /// </para>
    /// </summary>
    /// <param name="trigger">A short trigger label used for logs (e.g., "manual").</param>
    /// <returns><c>true</c> if a new rebuild task was started; otherwise <c>false</c>.</returns>
    public bool TryKickoffRebuildAsync(string trigger)
    {
        var state = (IndexBuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
        if (state is IndexBuildState.Building)
        {
            return false;
        }

        // Transition to Building. If another caller races us and already set Building, we treat that as "not started".
        var previous = (IndexBuildState)System.Threading.Interlocked.Exchange(ref s_indexBuildState, (int)IndexBuildState.Building);
        if (previous is IndexBuildState.Building)
        {
            return false;
        }

        System.Threading.Volatile.Write(ref s_indexBuildStartedUtcTicks, DateTime.UtcNow.Ticks);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, 0);
        System.Threading.Volatile.Write(ref s_indexBuildLastError, null);

        // Fire-and-forget rebuild. We persist the rebuilt snapshot to disk when available.
        Task.Run(() => RebuildAndPersist(trigger));
        return true;
    }

    /// <summary>
    /// Creates the quest index provider.
    /// </summary>
    /// <remarks>
    /// This type is registered with SPT DI and may be instantiated more than once. The provider uses static
    /// caches/locks so the process builds at most one index at a time regardless of DI lifetime.
    /// </remarks>
    public QuestIndexProvider(
        JsonUtil jsonUtil,
        QuestHelper questHelper,
        ProfileHelper profileHelper,
        SelectedProfileStore selection,
        QuestVisibilityStore questVisibility,
        SptQuestConfigProvider questConfig,
        ObjectiveMapAssigner objectiveMapAssigner,
        QuestZoneCatalogFileService questZoneCatalogFile,
        EventQuestCatalogFileService eventQuestCatalogFile,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderQuestAssortUnlockIndex questAssortUnlockIndex,
        ISptLogger<NyxsQuestTrackerMod> logger,
        SptDisplayNameResolver displayNameResolver)
    {
        _jsonUtil = jsonUtil;
        _questHelper = questHelper;
        _profileHelper = profileHelper;
        _selection = selection;
        _questVisibility = questVisibility;
        _questConfig = questConfig;
        _objectiveMapAssigner = objectiveMapAssigner;
        _questZoneCatalogFile = questZoneCatalogFile;
        _eventQuestCatalogFile = eventQuestCatalogFile;
        _mapLocale = mapLocale;
        _traderLocale = traderLocale;
        _questAssortUnlockIndex = questAssortUnlockIndex;
        _logger = logger;
        _displayNameResolver = displayNameResolver;
        // Intentionally no zone override config; server-side location DB does not contain quest trigger zones.
    }

    /// <summary>
    /// Kicks off a best-effort startup warm/persist asynchronously.
    /// <para>
    /// This method is intended to be called from the official startup lifecycle (PostDBModLoader).
    /// It does not block server startup, and it is safe to call multiple times.
    /// </para>
    /// </summary>
    public void KickoffStartupWarmAsync()
    {
        var state = (IndexBuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
        if (state is IndexBuildState.Building or IndexBuildState.Ready)
        {
            return;
        }

        // Allow re-kickoff if we previously failed or were never started.
        var previous = (IndexBuildState)System.Threading.Interlocked.Exchange(ref s_indexBuildState, (int)IndexBuildState.Building);
        if (previous is IndexBuildState.Building or IndexBuildState.Ready)
        {
            return;
        }

        System.Threading.Volatile.Write(ref s_indexBuildStartedUtcTicks, DateTime.UtcNow.Ticks);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, 0);
        System.Threading.Volatile.Write(ref s_indexBuildLastError, null);

        // Fire-and-forget. WarmAndPersistOnStartup owns its own retry logic if DB is not ready.
        Task.Run(() => WarmAndPersistOnStartup());
    }

    private void RebuildAndPersist(string trigger)
    {
        try
        {
            // Always force a rebuild here; "manual rebuild" means recompute from current DB.
            if (string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (manual).");
            }

            var index = GetOrBuild(forceRebuild: true, trigger: trigger);

            // If invoked while the DB is not hydrated, do not treat it as a hard failure.
            // Leave state as NotStarted so callers can retry later.
            if (index.Quests.Count == 0)
            {
                _logger.Error("[Nyx''s Quest Tracker] Quest index rebuild produced zero quests. DB may not be ready; rebuild aborted.");
                System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.NotStarted);
                System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = false
            });

            var hash = QuestIndexDiskCache.ComputeSha256Hex(bytes);
            var wrote = QuestIndexDiskCache.WriteIfChanged(bytes, hash);
            _logger.Debug($"[Nyx''s Quest Tracker] Rebuild persisted index to disk (changed={wrote}, sha256={hash}).");

            lock (s_gate)
            {
                s_cachedIndexContentHash = hash;
            }

            System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Ready);
            System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Quest index rebuild failed: {ex}");

            System.Threading.Volatile.Write(ref s_indexBuildLastError, ex.ToString());
            System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Failed);
            System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
        }
    }

    /// <summary>
    /// Best-effort startup warm that builds and persists the index once the SPT DB layer is available.
    /// <para>
    /// This method is intentionally idempotent and safe to call from multiple lifecycle/capture points.
    /// </para>
    /// </summary>
    public void WarmAndPersistOnStartup()
    {
        // Expose truthful state during startup so callers can reason about whether the index is available.
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Building);
        System.Threading.Volatile.Write(ref s_indexBuildStartedUtcTicks, DateTime.UtcNow.Ticks);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, 0);
        System.Threading.Volatile.Write(ref s_indexBuildLastError, null);

        if (System.Threading.Interlocked.Exchange(ref s_startupWarmCompleted, 1) != 0)
        {
            // Another lifecycle/capture point already completed the warm.
            System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Ready);
            System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
            return;
        }

        try
        {
            // Emit a single warning when a disk-backed snapshot is not present,
            // which implies a full rebuild is required for this run.
            var (indexPath, hashPath) = QuestIndexDiskCache.GetPaths();
            if (System.Threading.Interlocked.Exchange(ref s_startupRebuildWarningLogged, 1) == 0)
            {
                var snapshotPresent = File.Exists(indexPath) && File.Exists(hashPath);
                if (!snapshotPresent)
                {
                    _logger.Warning(
                        "[Nyx''s Quest Tracker] Quest index snapshot not found on disk; a full rebuild will run (async)."
                    );
                }
            }

            var index = GetOrBuild(forceRebuild: false, trigger: "startup");

            // If invoked before the DB is hydrated (e.g., during early mod load / web capture),
            // do not treat that as a hard failure. Allow a later lifecycle phase to retry.
            if (index.Quests.Count == 0)
            {
                if (System.Threading.Interlocked.Exchange(ref s_dbNotReadyLogged, 1) == 0)
                {
                    _logger.Info("[Nyx''s Quest Tracker] Startup warm skipped: DB not ready yet. Will retry when invoked later (e.g., PostDBModLoader).");
                }

                System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.NotStarted);
                System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
                System.Threading.Interlocked.Exchange(ref s_startupWarmCompleted, 0);
                return;
            }

            // Persist a deterministic representation for diffing/debugging.
            var bytes = JsonSerializer.SerializeToUtf8Bytes(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = false
            });

            var hash = QuestIndexDiskCache.ComputeSha256Hex(bytes);
            var wrote = QuestIndexDiskCache.WriteIfChanged(bytes, hash);
            _logger.Debug($"[Nyx''s Quest Tracker] Startup warm persisted index to disk (changed={wrote}, sha256={hash}).");

            lock (s_gate)
            {
                s_cachedIndexContentHash = hash;
            }

            System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Ready);
            System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
        }
        catch (Exception ex)
        {
            // Never break server startup; this is best-effort. Allow retry on next call.
            _logger.Error($"[Nyx''s Quest Tracker] Startup index warm/persist failed: {ex}");

            System.Threading.Volatile.Write(ref s_indexBuildLastError, ex.ToString());
            System.Threading.Volatile.Write(ref s_indexBuildState, (int)IndexBuildState.Failed);
            System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);

            System.Threading.Interlocked.Exchange(ref s_startupWarmCompleted, 0);
        }
    }

    private static string InferTrigger(IReadOnlyList<int>? statuses)
    {
        // SPT quest status integers vary by version/modpack; infer best-effort.
        // Common EFT statuses: 2=Started, 3=AvailableForFinish, 4=Success, 5=Fail.
        if (statuses is null || statuses.Count == 0)
        {
            return "Unknown";
        }

        if (statuses.Contains(4)) return "OnComplete";
        if (statuses.Contains(5)) return "OnFail";
        if (statuses.Contains(2) || statuses.Contains(3)) return "OnAccept";
        return "Unknown";
    }

    private QuestTreeIndexResponseDto BuildTreeFromIndex(QuestIndexResponseDto index, long buildDurationMs)
    {
        var quests = index.Quests;

        var questTraderById = quests
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
            .ToDictionary(q => q.QuestId, q => q.TraderId, StringComparer.OrdinalIgnoreCase);

        // Build edges by inverting quest link references.
        var prereqEdgesBySource = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var prereqEdgesByTarget = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesBySource = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesByTarget = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);

        void AddEdge(Dictionary<string, List<QuestLinkDtoV2>> bySource, Dictionary<string, List<QuestLinkDtoV2>> byTarget, string sourceId, string targetId, string trigger, IReadOnlyList<int>? statuses)
        {
            var targetTrader = questTraderById.TryGetValue(targetId, out var t) ? t : null;
            var edge = new QuestLinkDtoV2(trigger, sourceId, targetId, targetTrader, statuses);

            if (!bySource.TryGetValue(sourceId, out var sList))
            {
                sList = new List<QuestLinkDtoV2>();
                bySource[sourceId] = sList;
            }
            sList.Add(edge);

            if (!byTarget.TryGetValue(targetId, out var tList))
            {
                tList = new List<QuestLinkDtoV2>();
                byTarget[targetId] = tList;
            }
            tList.Add(edge);
        }

        foreach (var q in quests)
        {
            foreach (var link in q.Links)
            {
                if (string.IsNullOrWhiteSpace(link.TargetQuestId))
                {
                    continue;
                }

                if (string.Equals(link.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                {
                    // q depends on target, so target leads to q.
                    AddEdge(prereqEdgesBySource, prereqEdgesByTarget, link.TargetQuestId, q.QuestId, "Prerequisite", link.TargetStatuses);
                }
                else if (string.Equals(link.Kind, "FailsWhenTargetStatus", StringComparison.OrdinalIgnoreCase))
                {
                    // q fails when target hits statuses, so target influences q.
                    AddEdge(failEdgesBySource, failEdgesByTarget, link.TargetQuestId, q.QuestId, InferTrigger(link.TargetStatuses), link.TargetStatuses);
                }
            }
        }

        static IReadOnlyList<QuestLinkDtoV2> GetEdges(Dictionary<string, List<QuestLinkDtoV2>> dict, string questId)
            => dict.TryGetValue(questId, out var list) ? list : Array.Empty<QuestLinkDtoV2>();

        // Compute deterministic progression depth using prerequisite links (cross-trader).
        var prereqIdsByQuestId = quests
            .ToDictionary(
                q => q.QuestId,
                q => q.Links
                    .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.TargetQuestId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var depthByQuestId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int ComputeDepth(string questId)
        {
            if (depthByQuestId.TryGetValue(questId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(questId))
            {
                // Cycle detected; treat as very late to keep ordering deterministic.
                return depthByQuestId[questId] = 9999;
            }

            var prereqs = prereqIdsByQuestId.TryGetValue(questId, out var list) ? list : null;
            var depth = 0;
            if (prereqs is not null && prereqs.Count > 0)
            {
                depth = 1 + prereqs.Select(ComputeDepth).DefaultIfEmpty(0).Max();
            }

            visiting.Remove(questId);
            depthByQuestId[questId] = depth;
            return depth;
        }

        foreach (var q in quests)
        {
            if (!string.IsNullOrWhiteSpace(q.QuestId))
            {
                ComputeDepth(q.QuestId);
            }
        }

        var traders = quests
            .GroupBy(q => q.TraderId ?? "<missing-trader>", StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var traderId = g.Key;
                var traderName = g.Select(x => x.TraderName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

                // Build a trader-local topological order so intra-trader prerequisites are always respected.
                // When multiple quests are "ready" at the same step, use global prerequisite depth as a tie-break
                // to better reflect real unlock order (cross-trader gates), then apply level/side/name tie-breaks.
                var traderQuests = g.ToList();
                var traderQuestById = traderQuests
                    .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
                    .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

                var indegree = traderQuests.ToDictionary(q => q.QuestId, _ => 0, StringComparer.OrdinalIgnoreCase);
                var outgoing = traderQuests.ToDictionary(q => q.QuestId, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

                foreach (var q in traderQuests)
                {
                    var prereqsAll = prereqIdsByQuestId.TryGetValue(q.QuestId, out var list) ? list : null;
                    if (prereqsAll is null || prereqsAll.Count == 0)
                    {
                        continue;
                    }

                    foreach (var prereqId in prereqsAll)
                    {
                        // Only enforce ordering for prerequisites that are also owned by this trader.
                        if (!traderQuestById.ContainsKey(prereqId))
                        {
                            continue;
                        }

                        outgoing[prereqId].Add(q.QuestId);
                        indegree[q.QuestId] = indegree[q.QuestId] + 1;
                    }
                }

                int GlobalDepth(QuestIndexQuestDto q)
                    => depthByQuestId.TryGetValue(q.QuestId, out var d) ? d : 9999;

                int CompareReady(QuestIndexQuestDto a, QuestIndexQuestDto b)
                {
                    var cmp = (a.MinLevel ?? 0).CompareTo(b.MinLevel ?? 0);
                    if (cmp != 0) return cmp;

                    cmp = GlobalDepth(a).CompareTo(GlobalDepth(b));
                    if (cmp != 0) return cmp;

                    cmp = RequiredSideSortKey(a.RequiredSide).CompareTo(RequiredSideSortKey(b.RequiredSide));
                    if (cmp != 0) return cmp;

                    cmp = string.Compare(a.Name ?? a.QuestId, b.Name ?? b.QuestId, StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;

                    return string.Compare(a.QuestId, b.QuestId, StringComparison.OrdinalIgnoreCase);
                }

                var ready = new List<QuestIndexQuestDto>(traderQuests.Where(q => indegree.TryGetValue(q.QuestId, out var d) && d == 0));
                ready.Sort(CompareReady);

                var orderedQuests = new List<QuestIndexQuestDto>(traderQuests.Count);
                var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (ready.Count > 0)
                {
                    var next = ready[0];
                    ready.RemoveAt(0);

                    if (!emitted.Add(next.QuestId))
                    {
                        continue;
                    }

                    orderedQuests.Add(next);

                    foreach (var dst in outgoing[next.QuestId])
                    {
                        indegree[dst] = indegree[dst] - 1;
                        if (indegree[dst] == 0 && traderQuestById.TryGetValue(dst, out var dstReady) && !emitted.Contains(dstReady.QuestId))
                        {
                            ready.Add(dstReady);
                        }
                    }

                    ready.Sort(CompareReady);
                }

                // If we couldn't emit everything (cycle or inconsistent data), append remaining deterministically.
                if (orderedQuests.Count < traderQuests.Count)
                {
                    var remaining = traderQuests
                        .Where(q => !orderedQuests.Any(x => string.Equals(x.QuestId, q.QuestId, StringComparison.OrdinalIgnoreCase)))
                        .ToList();
                    remaining.Sort(CompareReady);
                    orderedQuests.AddRange(remaining);
                }

                var branches = orderedQuests
                    .Select(q =>
                    {
                        var prereqs = q.Links
                            .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                            .Select(l => l.TargetQuestId)
                            .Where(id => !string.IsNullOrWhiteSpace(id))
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        var mapFallback = q.DisplayLocation.Map;

                        // Build nested condition trees from flattened leaves.
                        List<QuestConditionNodeDto> BuildRoots(IReadOnlyList<QuestIndexObjectiveDto> objectiveDtos)
                        {
                            var flatLeaves = objectiveDtos
                                .SelectMany(o => o.Leaves.Select(l => (Leaf: l, RootConditionId: o.RootConditionId)))
                                .ToList();

                            var nodeByConditionId = new Dictionary<string, QuestConditionNodeDto>(StringComparer.OrdinalIgnoreCase);

                            foreach (var x in flatLeaves)
                            {
                                // ConditionId is the primary stable identifier for structural relationships (parentId + visibilityConditions).
                                var key = x.Leaf.ConditionId;
                                if (string.IsNullOrWhiteSpace(key))
                                {
                                    continue;
                                }

                                if (nodeByConditionId.ContainsKey(key))
                                {
                                    continue;
                                }

                                nodeByConditionId[key] = new QuestConditionNodeDto(
                                    ObjectiveId: x.Leaf.ObjectiveId,
                                    ConditionId: x.Leaf.ConditionId,
                                    RootConditionId: x.RootConditionId,
                                    QuestId: q.QuestId,
                                    Map: x.Leaf.Map ?? mapFallback,
                                    QuestType: x.Leaf.ConditionType,
                                    ConditionText: x.Leaf.ObjectiveText,
                                    RequiredCount: x.Leaf.RequiredCount,
                                    RequiredItems: x.Leaf.RequiredItems,
                                    CompletionState: "Unknown",
                                    ConditionIndex: x.Leaf.ConditionIndex,
                                    ParentId: x.Leaf.ParentId,
                                    VisibilityConditionTargets: x.Leaf.VisibilityConditionTargets ?? Array.Empty<string>(),
                                    Children: new List<QuestConditionNodeDto>()
                                );
                            }

                            // Attach nodes to their parents using parentId. Missing/unknown parents become roots.
                            var roots = new List<QuestConditionNodeDto>();
                            foreach (var node in nodeByConditionId.Values)
                            {
                                var parentId = node.ParentId;
                                if (!string.IsNullOrWhiteSpace(parentId) && nodeByConditionId.TryGetValue(parentId, out var parent))
                                {
                                    parent.Children.Add(node);
                                }
                                else
                                {
                                    roots.Add(node);
                                }
                            }

                            SortRecursive(roots);
                            return roots;
                        }

                        static int CompareNode(QuestConditionNodeDto a, QuestConditionNodeDto b)
                        {
                            var ai = a.ConditionIndex ?? int.MaxValue;
                            var bi = b.ConditionIndex ?? int.MaxValue;
                            var c = ai.CompareTo(bi);
                            return c != 0 ? c : string.Compare(a.ConditionId, b.ConditionId, StringComparison.OrdinalIgnoreCase);
                        }

                        static void SortRecursive(List<QuestConditionNodeDto> nodes)
                        {
                            nodes.Sort(CompareNode);
                            foreach (var n in nodes)
                            {
                                if (n.Children.Count > 0)
                                {
                                    SortRecursive(n.Children);
                                }
                            }
                        }

                        var objectives = BuildRoots(q.Objectives);
                        var failConditions = BuildRoots(q.FailObjectives);

                        var leadsTo = GetEdges(prereqEdgesBySource, q.QuestId);
                        var unlockedBy = GetEdges(prereqEdgesByTarget, q.QuestId);

                        // Cross-trader links + fail-based links.
                        var linked = new List<QuestLinkDtoV2>();
                        void AddLinked(IEnumerable<QuestLinkDtoV2> edges)
                        {
                            foreach (var e in edges)
                            {
                                var otherQuestId = string.Equals(e.SourceQuestId, q.QuestId, StringComparison.OrdinalIgnoreCase) ? e.TargetQuestId : e.SourceQuestId;
                                var otherTrader = questTraderById.TryGetValue(otherQuestId, out var t) ? t : null;
                                if (!string.IsNullOrWhiteSpace(otherTrader) && !string.Equals(otherTrader, traderId, StringComparison.OrdinalIgnoreCase))
                                {
                                    linked.Add(e);
                                }
                            }
                        }

                        AddLinked(GetEdges(failEdgesBySource, q.QuestId));
                        AddLinked(GetEdges(failEdgesByTarget, q.QuestId));
                        AddLinked(leadsTo);
                        AddLinked(unlockedBy);

                        // Dedupe linked by (source,target,trigger)
                        linked = linked
                            .GroupBy(e => $"{e.Trigger}:{e.SourceQuestId}->{e.TargetQuestId}", StringComparer.OrdinalIgnoreCase)
                            .Select(x => x.First())
                            .ToList();

                        // Trader assort unlocks are encoded outside quest rewards in SPT.
                        // We derive them from trader questassort.json at runtime.
                        var derivedRewards = _questAssortUnlockIndex.GetRewardsForQuest(q.QuestId);

                        var mergedRewards = MergeRewards(q.Rewards, derivedRewards);

                        return new QuestBranchDto(
                            QuestId: q.QuestId,
                            Title: q.Name,
                            TraderId: traderId,
                            MinLevel: q.MinLevel,
                            RequiredSide: q.RequiredSide,
                            PrerequisiteQuestIds: prereqs,
                            Rewards: mergedRewards,
                            StartingItems: q.StartingItems,
                            FailRewards: q.FailRewards,
                            CompletionState: "Unknown",
                            AcceptDelaySecondsMin: q.AcceptDelaySecondsMin,
                            AcceptDelaySecondsMax: q.AcceptDelaySecondsMax,
                            LeadsTo: leadsTo,
                            UnlockedBy: unlockedBy,
                            LinkedOtherTraderQuests: linked,
                            Objectives: objectives,
                            FailConditions: failConditions
                        );
                    })
                    .ToList();

                return new QuestTreeTraderDto(
                    TraderId: traderId,
                    Name: traderName,
                    Quests: branches
                );
            })
            .ToList();

        static int CountConditionNodes(IReadOnlyList<QuestConditionNodeDto> nodes)
        {
            var count = 0;
            var stack = new Stack<QuestConditionNodeDto>(nodes);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                count++;
                for (var i = 0; i < n.Children.Count; i++)
                {
                    stack.Push(n.Children[i]);
                }
            }

            return count;
        }

        var objectiveCount = traders.Sum(t => t.Quests.Sum(q => CountConditionNodes(q.Objectives)));

        var questCount = traders.Sum(t => t.Quests.Count);

        return new QuestTreeIndexResponseDto(
            ApiVersion: CurrentTreeApiVersion,
            IndexVersion: index.IndexVersion,
            GeneratedAtUtc: index.GeneratedAtUtc,
            BuildDurationMs: buildDurationMs,
            Stats: new QuestTreeIndexStatsDto(traders.Count, questCount, objectiveCount, unresolvedLeafCount: 0),
            Traders: traders
        );
    }

    /// <summary>
    /// Get the cached v2 tree index, or build it on-demand.
    /// </summary>
    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        // Ensure v1 index exists (also ensures diagnostics caches are populated).
        var index = GetOrBuild(forceRebuild);

        if (!forceRebuild && s_cachedTree is not null && s_cachedTreeContentHash is not null &&
            s_cachedTreeContentHash.Equals(index.IndexVersion, StringComparison.Ordinal))
        {
            return s_cachedTree;
        }

        lock (s_gate)
        {
            if (!forceRebuild && s_cachedTree is not null && s_cachedTreeContentHash is not null &&
                s_cachedTreeContentHash.Equals(index.IndexVersion, StringComparison.Ordinal))
            {
                return s_cachedTree;
            }

            var sw = Stopwatch.StartNew();
            var tree = BuildTreeFromIndex(index, sw.ElapsedMilliseconds);
            s_cachedTree = tree;
            s_cachedTreeContentHash = index.IndexVersion;
            return tree;
        }
    }

    /// <summary>
    /// Returns the raw quest table as loaded from SPT's database.
    /// This is the same source of truth used to build the QuestBoard index.
    /// </summary>
    public IReadOnlyList<SptQuest> GetRawQuestsFromDb()
    {
        // Do not cache here; callers use this for debugging the live DB shape.
        return _questHelper.GetQuestsFromDb();
    }

    /// <summary>
    /// Get the cached quest index, or build it on-demand.
    /// </summary>
    public QuestIndexResponseDto GetOrBuild(bool forceRebuild = false)
    {
        return GetOrBuild(forceRebuild, trigger: null);
    }

    /// <summary>
    /// Get the cached quest index, or build it on-demand.
    /// </summary>
    public QuestIndexResponseDto GetOrBuild(bool forceRebuild, string? trigger)
    {

        var filterSignature = GetCurrentFilterSignature();

        // If cached index was built under a different visibility/profile-side filter, rebuild even when forceRebuild=false.
        if (!forceRebuild && s_cached is not null && s_cachedFilterSignature is not null &&
            s_cachedFilterSignature.Equals(filterSignature, StringComparison.Ordinal))
        {
            return s_cached;
        }

        if (!forceRebuild && s_cached is not null && s_cachedFilterSignature is not null &&
            !s_cachedFilterSignature.Equals(filterSignature, StringComparison.Ordinal))
        {
            forceRebuild = true;
            trigger = string.IsNullOrWhiteSpace(trigger) ? "filter_changed" : trigger;
        }

        lock (s_gate)
        {

            if (!forceRebuild && s_cached is not null && s_cachedFilterSignature is not null &&
                s_cachedFilterSignature.Equals(filterSignature, StringComparison.Ordinal))
            {
                return s_cached;
            }

            if (forceRebuild)
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (forceRebuild=true).");
            }

            var cachePresentBeforeBuild = s_cached is not null;
            var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");

            var (dto, unknownConditionTypes, success, contentHash) = BuildIndex();

            // If a rebuild produced identical content, keep the previous cached instance
            // (stable GeneratedAtUtc + stable IndexVersion) to make UI diffing reliable.
            if (s_cached is not null && s_cachedIndexContentHash is not null &&
                contentHash.Equals(s_cachedIndexContentHash, StringComparison.Ordinal))
            {
                dto = s_cached;
            }

            if (success)
            {
                s_cached = dto;
                s_cachedIndexContentHash = contentHash;
                s_cachedFilterSignature = filterSignature;
            }

            var triggerLabel = trigger ?? (forceRebuild ? "rebuild" : "request");
            var unknownTop = unknownConditionTypes.Count == 0
                ? "none"
                : string.Join(", ", unknownConditionTypes
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .Select(kv => $"{kv.Key}={kv.Value}"));

            _logger.Info(
                $"[Nyx''s Quest Tracker] Quest index build {(success ? "succeeded" : "failed")} " +
                $"(trigger={triggerLabel}, cachePresent={cachePresentBeforeBuild}, rebuildReason={rebuildReason}, forceRebuild={forceRebuild}, quests={dto.Stats.QuestCount}, roots={dto.Stats.ObjectiveRootCount}, leaves={dto.Stats.ObjectiveLeafCount}, ms={dto.BuildDurationMs}, unknownTypesTop={unknownTop}).");

            return dto;
        }
    }

    /// <summary>
    /// Get cached condition/map diagnostics for the last index build.
    /// </summary>
    public ConditionDiagnosticsResponseDto GetOrBuildConditionDiagnostics(bool forceRebuild = false)
    {
        // Ensure the index and diagnostics are built together.
        GetOrBuild(forceRebuild);

        lock (s_gate)
        {
            return s_cachedConditionDiagnostics ?? new ConditionDiagnosticsResponseDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                MapCatalog: BuildNoMapCatalogDiagnostics(),
                ConditionTypes: [],
                UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], [])
            );
        }
    }

    /// <summary>
    /// Get cached quest min-level diagnostics for the last index build.
    /// </summary>
    public MinLevelDiagnosticsResponseDto GetOrBuildMinLevelDiagnostics(bool forceRebuild = false)
    {
        // Ensure the index and diagnostics are built together.
        GetOrBuild(forceRebuild);

        lock (s_gate)
        {
            return s_cachedMinLevelDiagnostics ?? new MinLevelDiagnosticsResponseDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                MaxValidLevel: MaxValidQuestLevel,
                InvalidExtractedCount: 0,
                InvalidExtracted: []
            );
        }
    }

    /// <summary>
    /// Get a per-quest view of objectives and map resolution results for diagnostics.
    /// </summary>
    public QuestDiagnosticsResponseDto? TryGetQuestDiagnostics(string questId, bool forceRebuild = false)
    {
        var index = GetOrBuild(forceRebuild);
        var quest = index.Quests.FirstOrDefault(q => q.QuestId.Equals(questId, StringComparison.OrdinalIgnoreCase));
        if (quest is null)
        {
            return null;
        }

        var leaves = quest.Objectives.SelectMany(o => o.Leaves).ToList();
        var resolved = leaves.Count(l => l.Map is not null && l.Map.Source != MapSource.Unresolved && l.Map.Source != MapSource.CatalogUnavailable);
        var unresolved = leaves.Count - resolved;

        return new QuestDiagnosticsResponseDto(
            GeneratedAtUtc: index.GeneratedAtUtc,
            QuestId: quest.QuestId,
            Name: quest.Name,
            TraderId: quest.TraderId,
            ObjectiveRootCount: quest.ObjectiveRootCount,
            ObjectiveLeafCount: quest.ObjectiveLeafCount,
            MapResolvedLeafCount: resolved,
            MapUnresolvedLeafCount: unresolved,
            Objectives: quest.Objectives
        );
    }

    internal QuestTreeDebugDto? TryGetQuestTreeDebug(string questId, bool includeTree = false, bool forceRebuild = false)
    {
        // This endpoint is intended for development-time inspection and should be resilient:
        // do not allow one malformed quest to break the response.
        try
        {
            var questsFromDb = _questHelper.GetQuestsFromDb();
            var quest = questsFromDb.FirstOrDefault(q => q.Id.ToString().Equals(questId, StringComparison.OrdinalIgnoreCase));
            if (quest is null)
            {
                return null;
            }

            var name = quest.Name ?? quest.QuestName;
            var questName = _displayNameResolver.QuestNameOrId(questId, name);

            var finishConditions = quest.Conditions?.AvailableForFinish ?? [];

            // Serialize each root to JsonElement using SPT's JsonUtil so IDs (MongoId/ObjectId) become native strings.
            var roots = new List<JsonElement>(finishConditions.Count);
            foreach (var cond in finishConditions)
            {
                try { roots.Add(SerializeToJsonElement(cond)); }
                catch { /* ignore bad roots for debug; we'll still return what we can */ }
            }

            var leaves = new List<QuestTreeDebugNodeDto>(256);
            var nodeCount = 0;

            for (var r = 0; r < roots.Count; r++)
            {
                WalkConditionNode(roots[r], $"root[{r}]", 0, leaves, ref nodeCount);
            }

            return new QuestTreeDebugDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                QuestId: questId,
                QuestName: questName,
                RootsCount: roots.Count,
                NodeCount: nodeCount,
                LeafCount: leaves.Count,
                Leaves: leaves,
                Roots: includeTree ? roots : null
            );
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] TryGetQuestTreeDebug failed for quest {questId}: {ex}");
            return null;
        }
    }
    //Start paste
    internal QuestTreeDebugDto BuildQuestTreeDebug(string? questId, bool includeRoots)
    {
        var targetQuestId = string.IsNullOrWhiteSpace(questId)
            ? "597a0f5686f774273b74f676"
            : questId!;

        var quests = _questHelper.GetQuestsFromDb();
        var quest = quests.FirstOrDefault(q => string.Equals(q.Id, targetQuestId, StringComparison.OrdinalIgnoreCase));
        if (quest == null)
        {
            return new QuestTreeDebugDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                QuestId: targetQuestId,
                QuestName: "<not-found>",
                RootsCount: 0,
                NodeCount: 0,
                LeafCount: 0,
                Leaves: Array.Empty<QuestTreeDebugNodeDto>(),
                Roots: includeRoots ? new object[] { new { error = "Quest not found" } } : null
            );
        }

        var finishConditions = quest.Conditions?.AvailableForFinish ?? [];
        var roots = new List<JsonElement>(finishConditions.Count);
        foreach (var cond in finishConditions)
        {
            try
            {
                var json = JsonSerializer.Serialize(cond);
                using var doc = JsonDocument.Parse(json);
                roots.Add(doc.RootElement.Clone());
            }
            catch
            {
                // swallow; debug should be best-effort
            }
        }

        var leaves = new List<QuestTreeDebugNodeDto>(64);
        var nodeCount = 0;
        var leafCount = 0;

        for (var i = 0; i < roots.Count; i++)
        {
            WalkDebug(
                node: roots[i],
                path: $"root[{i}]",
                depth: 0,
                leaves: leaves,
                ref nodeCount,
                ref leafCount);
        }

        return new QuestTreeDebugDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            QuestId: quest.Id,
            QuestName: quest.Name ?? quest.QuestName ?? "<unknown>",
            RootsCount: roots.Count,
            NodeCount: nodeCount,
            LeafCount: leafCount,
            Leaves: leaves,
            Roots: includeRoots ? roots.Select(r => JsonSerializer.Deserialize<object>(r.GetRawText())).ToArray() : null
        );
    }

    private static void WalkDebug(
        JsonElement node,
        string path,
        int depth,
        List<QuestTreeDebugNodeDto> leaves,
        ref int nodeCount,
        ref int leafCount)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        nodeCount++;

        var conditionType =
            TryGetString(node, "conditionType") ??
            TryGetString(node, "ConditionType") ??
            "<missing-conditionType>";

        var resolved = ConditionIdResolver.Resolve(node, conditionType);

        var keys = node.EnumerateObject().Select(p => p.Name).ToArray();

        var (children, childSources) = FindChildConditions(node);
        var childList = children.ToList();
        var isLeaf = childList.Count == 0;

        if (isLeaf)
        {
            leafCount++;

            leaves.Add(new QuestTreeDebugNodeDto(path, depth, conditionType, TryGetString(node, "id"), TryGetString(node, "_id"), resolved.ConditionId, resolved.Source.ToString().ToLowerInvariant(), keys, childSources, 0, true));

            return;
        }

        // Non-leaf: still record it if you want later; for now we only return leaves like before.
        for (var i = 0; i < childList.Count; i++)
        {
            WalkDebug(childList[i], $"{path}/{i}", depth + 1, leaves, ref nodeCount, ref leafCount);
        }
    }

    private static (IEnumerable<JsonElement> Children, string[] ChildSources) FindChildConditions(JsonElement node)
    {
        // Known shapes first (explicit + debuggable)
        var sources = new List<string>(4);
        var children = new List<JsonElement>(8);

        void AddFromArray(JsonElement arr, string sourceName)
        {
            if (arr.ValueKind != JsonValueKind.Array) return;
            var any = false;

            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                // leaf/group nodes both qualify as "condition objects" if they have conditionType.
                if (LooksLikeConditionObject(item))
                {
                    children.Add(item);
                    any = true;
                }
                else
                {
                    // wrapper object; scan inside
                    foreach (var nested in EnumerateConditionObjectsInValue(item))
                    {
                        children.Add(nested);
                        any = true;
                    }
                }
            }

            if (any) sources.Add(sourceName);
        }

        if (node.TryGetProperty("conditions", out var directConditions))
        {
            AddFromArray(directConditions, "conditions");
        }

        if (node.TryGetProperty("counter", out var counterObj) && counterObj.ValueKind == JsonValueKind.Object)
        {
            if (counterObj.TryGetProperty("conditions", out var counterConditions))
            {
                AddFromArray(counterConditions, "counter.conditions");
            }
        }

        if (node.TryGetProperty("visibilityConditions", out var vis))
        {
            AddFromArray(vis, "visibilityConditions");
        }

        // Generic fallback scan: if nothing found in known shapes, scan all properties recursively.
        if (children.Count == 0)
        {
            foreach (var prop in node.EnumerateObject())
            {
                foreach (var nested in EnumerateConditionObjectsInValue(prop.Value))
                {
                    children.Add(nested);
                }
            }

            if (children.Count > 0)
            {
                sources.Add("generic-scan");
            }
        }

        return (children, sources.ToArray());
    }

    private static IEnumerable<JsonElement> EnumerateConditionObjectsInValue(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    if (LooksLikeConditionObject(value))
                    {
                        yield return value;
                        yield break;
                    }

                    foreach (var prop in value.EnumerateObject())
                    {
                        foreach (var nested in EnumerateConditionObjectsInValue(prop.Value))
                        {
                            yield return nested;
                        }
                    }

                    yield break;
                }

            case JsonValueKind.Array:
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        foreach (var nested in EnumerateConditionObjectsInValue(item))
                        {
                            yield return nested;
                        }
                    }

                    yield break;
                }

            default:
                yield break;
        }
    }

    private static bool LooksLikeConditionObject(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (obj.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
        {
            return true;
        }

        return obj.TryGetProperty("ConditionType", out ct) && ct.ValueKind == JsonValueKind.String;
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!obj.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
    //end paste
    private static void WalkConditionNode(
        JsonElement node,
        string path,
        int depth,
        List<QuestTreeDebugNodeDto> leaves,
        ref int nodeCount)
    {
        nodeCount++;

        string? conditionType = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
        {
            conditionType = ct.GetString();
        }

        string? id = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
        {
            id = idEl.GetString();
        }

        string? mongoId = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("_id", out var midEl) && midEl.ValueKind == JsonValueKind.String)
        {
            mongoId = midEl.GetString();
        }

        var keys = new List<string>();
        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in node.EnumerateObject())
            {
                keys.Add(p.Name);
            }
            keys.Sort(StringComparer.OrdinalIgnoreCase);
        }

        // Group nodes typically contain a "conditions" array.
        if (node.ValueKind == JsonValueKind.Object
            && node.TryGetProperty("conditions", out var children)
            && children.ValueKind == JsonValueKind.Array)
        {
            var idx = 0;
            foreach (var child in children.EnumerateArray())
            {
                WalkConditionNode(child, $"{path}.conditions[{idx}]", depth + 1, leaves, ref nodeCount);
                idx++;
            }

            return;
        }

        // Leaf node: record diagnostics.
        var resolvedId = id ?? mongoId ?? "<missing-id>";
        var idSource = id is not null ? "id" : mongoId is not null ? "_id" : "missing";

        leaves.Add(new QuestTreeDebugNodeDto(path, depth, conditionType ?? "<missing-conditionType>", id, mongoId, resolvedId, idSource, keys, Array.Empty<string>(), 0, true));
    }


    private static MapCatalogDiagnosticsDto BuildNoMapCatalogDiagnostics()
    {
        // Location DB map catalog provider has been removed in favor of a deterministic identity registry + locale.
        // Diagnostics keep the response shape stable for existing endpoints.
        return new MapCatalogDiagnosticsDto(
            CatalogAvailable: false,
            LocationsDirectory: null,
            MapCount: MapIdentityRegistry.CanonicalIdsInUiOrder.Count);
    }


    private (QuestIndexResponseDto Dto, Dictionary<string, int> UnknownConditionTypes, bool Success, string ContentHash) BuildIndex()
    {
        try
        {
            var sw = Stopwatch.StartNew();
            var unknownConditionTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var buildErrors = new List<string>(64);
            var serializationFailures = 0;
            var emptyLeafRootWarnings = 0;
            var conditionDiagnostics = new ConditionDiagnosticsCollector();
            var minLevelAnomalies = new List<MinLevelAnomalyDto>(16);
            MapCatalog? mapCatalog = null;
            var mapCatalogDiagnostics = BuildNoMapCatalogDiagnostics();
            var mapResolutionCounters = new MapResolutionCounters();

            // Ensure the shipped/runtime quest zone catalog exists and is loaded for this build.
            // This catalog is the single source of truth for zoneId -> mapId until a future client scraper updates it.
            _questZoneCatalogFile.LoadOrCreate();

            // Ensure the shipped/runtime event quest catalog exists and is loaded for this build.
            // Step 1 uses SPT's quest.json (eventQuests) only to seed the runtime file when missing.
            _eventQuestCatalogFile.LoadOrCreate();

            List<SptQuest> questsFromDb;
            try
            {
                questsFromDb = _questHelper.GetQuestsFromDb();
            }
            catch (SPTarkov.Server.Core.Exceptions.Database.DatabaseNullException)
            {
                // Database import hasn't completed yet. Treat as "not ready" and retry later without log spam.
                if (System.Threading.Interlocked.Exchange(ref s_dbNotReadyLogged, 1) == 0)
                {
                    _logger.Info("[Nyx''s Quest Tracker] Database not ready yet; deferring quest index build until import completes.");
                }

                questsFromDb = [];
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Failed to read quests from DB: {ex}");
                questsFromDb = [];
            }

            var questNameHintsById = questsFromDb
                .Where(q => q is not null)
                .ToDictionary(q => q.Id.ToString(), q => q.Name ?? q.QuestName, StringComparer.OrdinalIgnoreCase);

            var quests = new List<QuestIndexQuestDto>(questsFromDb.Count);
            var profileSide = GetSelectedProfileSideToken();
            var visibility = _questVisibility.Get();
            var questConfig = _questConfig.GetOrLoad();

            var totalObjectiveRoots = 0;
            var totalObjectiveLeaves = 0;

            foreach (var quest in questsFromDb)
            {
                var questId = quest.Id.ToString();

                // Apply profile-side and event-quest visibility filters before indexing this quest.
                var requiredSide = questConfig.TryGetRequiredSideOverride(questId) ?? NormalizeRequiredSide(quest.Side);
                if (!IsQuestVisibleForProfile(requiredSide, profileSide))
                {
                    continue;
                }

                var eventCategory = _eventQuestCatalogFile.GetCategory(questId);
                if (eventCategory != EventQuestCategory.None)
                {
                    var showCategory = eventCategory switch
                    {
                        EventQuestCategory.Christmas => visibility.ShowChristmasEventQuests,
                        EventQuestCategory.Halloween => visibility.ShowHalloweenEventQuests,
                        EventQuestCategory.MortarStrikes => visibility.ShowMortarStrikesEventQuests,
                        _ => visibility.ShowAllEventQuests,
                    };

                    if (!showCategory)
                    {
                        continue;
                    }
                }

                var name = quest.Name ?? quest.QuestName;
                var displayQuestName = _displayNameResolver.QuestNameOrId(questId, name);

                string? dbLocation;
                try { dbLocation = quest.Location; }
                catch { dbLocation = null; }

                string? traderId;
                try { traderId = quest.TraderId.ToString(); }
                catch { traderId = null; }

                var finishConditions = quest.Conditions?.AvailableForFinish ?? [];
                var startConditions = quest.Conditions?.AvailableForStart ?? [];
                var failConditions = quest.Conditions?.Fail ?? [];

                var minLevel = ExtractMinLevel(questId, displayQuestName, startConditions, minLevelAnomalies);

                // Serialize each condition safely; never let one bad condition break the whole index.
                // Serialization failures are treated as build errors (but do not abort the build).
                var finishRoots = new List<JsonElement>(finishConditions.Count);
                foreach (var cond in finishConditions)
                {
                    try
                    {
                        finishRoots.Add(SerializeToJsonElement(cond));
                    }
                    catch (Exception ex)
                    {
                        serializationFailures++;
                        var typeName = cond?.GetType().FullName ?? "null";
                        var msg = $"Failed to serialize finish condition ({typeName}) for quest {questId}: {ex.Message}";
                        buildErrors.Add(msg);
                        _logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                    }
                }

                var failRoots = new List<JsonElement>(failConditions.Count);
                foreach (var cond in failConditions)
                {
                    try
                    {
                        failRoots.Add(SerializeToJsonElement(cond));
                    }
                    catch (Exception ex)
                    {
                        serializationFailures++;
                        var typeName = cond?.GetType().FullName ?? "null";
                        var msg = $"Failed to serialize fail condition ({typeName}) for quest {questId}: {ex.Message}";
                        buildErrors.Add(msg);
                        _logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                    }
                }

                IReadOnlyList<QuestIndexObjectiveDto> objectives;
                IReadOnlyList<QuestIndexObjectiveDto> failObjectives;

                try
                {
                    // Flatten the condition trees (Milestone 1/2).
                    objectives = ConditionFlattener.BuildObjectives(finishRoots, unknownConditionTypes, conditionDiagnostics);
                }
                catch (QuestDataBoundsException ex)
                {
                    var msg = $"Finish condition bounds error for quest {questId}: {ex.Message} (path={ex.Path}, conditionType={ex.ConditionType})";
                    buildErrors.Add(msg);
                    _logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                    objectives = Array.Empty<QuestIndexObjectiveDto>();
                }

                try
                {
                    // Flatten fail conditions too; these are stored for UI display.
                    failObjectives = ConditionFlattener.BuildObjectives(failRoots, unknownConditionTypes, conditionDiagnostics);
                }
                catch (QuestDataBoundsException ex)
                {
                    var msg = $"Fail condition bounds error for quest {questId}: {ex.Message} (path={ex.Path}, conditionType={ex.ConditionType})";
                    buildErrors.Add(msg);
                    _logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
                    failObjectives = Array.Empty<QuestIndexObjectiveDto>();
                }

                // Warn for empty-leaf roots (but still emit them).
                for (var i = 0; i < objectives.Count; i++)
                {
                    if (objectives[i].Leaves.Count == 0)
                    {
                        emptyLeafRootWarnings++;
                        _logger.Warning($"[Nyx''s Quest Tracker] Empty objective root emitted (questId={questId}, rootConditionId={objectives[i].RootConditionId}, rootConditionType={objectives[i].RootConditionType}).");
                    }
                }
                for (var i = 0; i < failObjectives.Count; i++)
                {
                    if (failObjectives[i].Leaves.Count == 0)
                    {
                        emptyLeafRootWarnings++;
                        _logger.Warning($"[Nyx''s Quest Tracker] Empty fail objective root emitted (questId={questId}, rootConditionId={failObjectives[i].RootConditionId}, rootConditionType={failObjectives[i].RootConditionType}).");
                    }
                }

                // Best-effort locale text for objective leaves (Milestone 3).
                // If a leaf cannot be resolved, the UI will fall back to displaying the ObjectiveId.
                objectives = PopulateObjectiveTexts(questId, objectives, questNameHintsById);
                failObjectives = PopulateObjectiveTexts(questId, failObjectives, questNameHintsById);

                // Best-effort item labels for item requirements. Defaults to ShortName when present.
                objectives = PopulateObjectiveItemLabels(objectives);

                // Resolve maps and finalize stable IDs + resolution state (Milestone 2, pre-Milestone 3 hardening).
                // NOTE: we do this after PopulateObjectiveTexts so MapResolver can use objective text to disambiguate
                // duplicate zone names (e.g. "ZoneGasStation" on both Customs and Shoreline).
                objectives = FinalizeObjectives(questId, dbLocation, objectives, mapCatalog, mapResolutionCounters);
                failObjectives = FinalizeObjectives(questId, dbLocation, failObjectives, mapCatalog, mapResolutionCounters);

                if (!visibility.ShowArenaQuests && QuestContainsArenaObjectives(objectives, failObjectives))
                {
                    continue;
                }

                // Extract quest-to-quest links (prereqs, fail conditions) from the DB condition trees.
                // This is best-effort and designed to tolerate modded condition shapes.
                var links = ExtractQuestLinks(questId, startConditions, failConditions, unknownConditionTypes);

                // Extract start/unlock accept-delay (availableAfter + optional dispersion) from start conditions.
                // This is purely descriptive metadata for UI; no live countdown is tracked.
                var (acceptDelayMinSeconds, acceptDelayMaxSeconds) = ExtractAcceptDelaySecondsRange(questId, startConditions, unknownConditionTypes);

                // Derive a UI-friendly quest location.
                // Vanilla uses "any" for mixed-map and map-less quests; we emulate that by deriving from resolved objective maps.
                var displayLocation = DeriveDisplayLocation(objectives);

                // Best-effort quest rewards (UI display only).
                var rewards = ExtractQuestSuccessRewards(questId, traderId, quest);


                // Best-effort starting item grants (UI display only).
                var startingItems = ExtractQuestStartedItemRewards(questId, traderId, quest);

                // Best-effort fail rewards (UI display only).
                var failRewards = ExtractQuestFailRewards(questId, traderId, quest);
                var rootCount = objectives.Count;
                var leafCount = objectives.Sum(o => o.Leaves.Count);

                totalObjectiveRoots += rootCount;
                totalObjectiveLeaves += leafCount;

                quests.Add(new QuestIndexQuestDto(
                    QuestId: questId,
                    NameLocaleKey: name,
                    Name: displayQuestName,
                    TraderId: traderId,
                    TraderName: _traderLocale.GetNickname(traderId),
                    DbLocation: dbLocation,
                    DisplayLocation: displayLocation,
                    MinLevel: minLevel,
                    RequiredSide: requiredSide,
                    AcceptDelaySecondsMin: acceptDelayMinSeconds,
                    AcceptDelaySecondsMax: acceptDelayMaxSeconds,
                    Rewards: rewards,
                    StartingItems: startingItems,
                    FailRewards: failRewards,
                    Links: links,
                    ObjectiveRootCount: rootCount,
                    ObjectiveLeafCount: leafCount,
                    Status: 0,
                    Objectives: objectives,
                    FailObjectives: failObjectives
                ));
            }

            // Infer missing quest minLevel values from prerequisite chains (best-effort, deterministic).
            // Any quest that remains unknown after inference defaults to level 1 for UI simplicity.
            quests = ApplyInferredMinLevels(quests);

            // Deterministic ordering for UI stability.
            quests = quests
                .OrderBy(q => q.TraderId is null)
                .ThenBy(q => q.TraderId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Deterministic content hash (exclude GeneratedAtUtc/build duration).
            var stats = new QuestIndexStatsDto(
                QuestCount: quests.Count,
                ObjectiveRootCount: totalObjectiveRoots,
                ObjectiveLeafCount: totalObjectiveLeaves,
                MapResolvedLeafCount: mapResolutionCounters.Resolved,
                MapUnresolvedLeafCount: mapResolutionCounters.Unresolved,
                MapResolvedByLocationIdCount: mapResolutionCounters.ResolvedByLocationId,
                MapResolvedByZoneIdCount: mapResolutionCounters.ResolvedByZoneId,
                MapResolvedByAliasCount: mapResolutionCounters.ResolvedByAlias,
                MapResolvedByTargetCount: mapResolutionCounters.ResolvedByTarget
            );

            var contentHash = ComputeContentHash(CurrentApiVersion, stats, quests);
            var indexVersion = contentHash;

            sw.Stop();

            var dto = new QuestIndexResponseDto(
                ApiVersion: CurrentApiVersion,
                IndexVersion: indexVersion,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: sw.ElapsedMilliseconds,
                Stats: stats,
                Quests: quests
            );

            // Cache diagnostics for debug endpoints.
            var mapResolutionStats = mapResolutionCounters.ToDto();
            s_cachedConditionDiagnostics = new ConditionDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MapCatalog: mapCatalogDiagnostics,
                ConditionTypes: conditionDiagnostics.ToDtos(),
                UnknownConditionTypes: unknownConditionTypes,
                MapResolutionStats: mapResolutionStats
            );

            s_cachedMinLevelDiagnostics = new MinLevelDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MaxValidLevel: MaxValidQuestLevel,
                InvalidExtractedCount: minLevelAnomalies.Count,
                InvalidExtracted: minLevelAnomalies
                    .OrderByDescending(x => x.ExtractedLevel)
                    .ThenBy(x => x.QuestId, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            );

            // Consider a "successful" build to be one where we actually read quests and
            // stayed within defined bounds (serialization + bounds errors are build-failing).
            // Unknown condition types are *warnings only* and never fail the build.
            var success = questsFromDb.Count > 0 && buildErrors.Count == 0;

            if (buildErrors.Count > 0)
            {
                var top = string.Join(" | ", buildErrors.Take(8));
                _logger.Error($"[Nyx''s Quest Tracker] Quest index build encountered {buildErrors.Count} error(s). Top: {top}");
            }

            if (unknownConditionTypes.Count > 0)
            {
                var unknownTop = string.Join(", ", unknownConditionTypes
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .Select(kv => $"{kv.Key}={kv.Value}"));
                _logger.Warning($"[Nyx''s Quest Tracker] Unknown condition types observed (count={unknownConditionTypes.Count}). Top: {unknownTop}");
            }

            return (dto, unknownConditionTypes, success, contentHash);
        }
        catch (Exception ex)
        {
            // Never throw from the index builder—callers must always get a response.
            _logger.Error($"[Nyx''s Quest Tracker] Fatal error building quest index (returning empty index): {ex}");

            var emptyStats = new QuestIndexStatsDto(QuestCount: 0, ObjectiveRootCount: 0, ObjectiveLeafCount: 0);
            var emptyHash = ComputeContentHash(CurrentApiVersion, emptyStats, Array.Empty<QuestIndexQuestDto>());

            var dto = new QuestIndexResponseDto(
                ApiVersion: CurrentApiVersion,
                IndexVersion: emptyHash,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: 0,
                Stats: emptyStats,
                Quests: []
            );

            s_cachedConditionDiagnostics = new ConditionDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MapCatalog: BuildNoMapCatalogDiagnostics(),
                ConditionTypes: [],
                UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], [])
            );

            s_cachedMinLevelDiagnostics = new MinLevelDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MaxValidLevel: MaxValidQuestLevel,
                InvalidExtractedCount: 0,
                InvalidExtracted: []
            );

            return (dto, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), Success: false, ContentHash: dto.IndexVersion);
        }
    }

    private static string ComputeContentHash(string apiVersion, QuestIndexStatsDto stats, IReadOnlyList<QuestIndexQuestDto> quests)
    {
        // Serialize a stable projection (no timestamps, no build duration).
        var payload = new
        {
            apiVersion,
            stats,
            quests
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false
        });

        var bytes = Encoding.UTF8.GetBytes(json);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static QuestDisplayLocationDto DeriveDisplayLocation(IReadOnlyList<QuestIndexObjectiveDto> objectives)
    {
        // Collect distinct resolved map IDs across all objective leaves.
        var resolved = objectives
            .SelectMany(o => o.Leaves)
            .Select(l => l.Map)
            .Where(m => m is not null && m.Source != MapSource.Unresolved && m.Source != MapSource.CatalogUnavailable)
            .Cast<MapRefDto>()
            .Where(m => !string.IsNullOrWhiteSpace(m.Id))
            .ToList();

        var unique = resolved
            .GroupBy(m => m.Id!, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        if (unique.Count == 1)
        {
            // Single-map quest: display that map.
            return new QuestDisplayLocationDto(
                Kind: "Map",
                Map: unique[0]
            );
        }

        // Mixed-map or map-less quest: display Any Location.
        return new QuestDisplayLocationDto(Kind: "AnyLocation");
    }

    private IReadOnlyList<QuestRewardDto> MergeRewards(IReadOnlyList<QuestRewardDto>? baseRewards, IReadOnlyList<QuestRewardDto>? derivedRewards)
    {
        if ((baseRewards is null || baseRewards.Count == 0) && (derivedRewards is null || derivedRewards.Count == 0))
        {
            return Array.Empty<QuestRewardDto>();
        }

        var merged = new List<QuestRewardDto>((baseRewards?.Count ?? 0) + (derivedRewards?.Count ?? 0));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(QuestRewardDto r)
        {
            var key = $"{r.Type}|{r.Label}|{(r.Amount.HasValue ? r.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null")}";
            if (seen.Add(key))
            {
                merged.Add(r);
            }
        }

        if (baseRewards is not null)
        {
            for (var i = 0; i < baseRewards.Count; i++)
            {
                Add(baseRewards[i]);
            }
        }

        if (derivedRewards is not null)
        {
            for (var i = 0; i < derivedRewards.Count; i++)
            {
                Add(derivedRewards[i]);
            }
        }

        return merged;
    }

    private IReadOnlyList<QuestRewardDto> ExtractQuestSuccessRewards(string questId, string? traderId, SptQuest quest)
    {
        JsonElement questJson;
        try
        {
            questJson = SerializeToJsonElement(quest);
        }
        catch
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(rewardsObj, "Success", out var successArr) || successArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(8);

        foreach (var reward in successArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetStringIgnoreCase(reward, "type") ?? "";
            if (string.IsNullOrWhiteSpace(type))
            {
                type = "Unknown";
            }

            if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
            {
                var amt = TryGetIntIgnoreCase(reward, "value") ?? TryGetIntIgnoreCase(reward, "Value");
                results.Add(new QuestRewardDto("Experience", "EXP", amt));
                continue;
            }

            if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = TryGetStringIgnoreCase(reward, "target") ?? traderId;
                var nick = !string.IsNullOrWhiteSpace(targetTraderId) ? _traderLocale.GetNickname(targetTraderId) : null;
                var v = TryGetDoubleIgnoreCase(reward, "value");
                var label = nick is null ? "Trader Rep" : $"{nick} Rep";
                if (v.HasValue)
                {
                    var sign = v.Value >= 0 ? "+" : "";
                    label = $"{label} {sign}{v.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}";
                }

                results.Add(new QuestRewardDto("TraderStanding", label, null));
                continue;
            }

            if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                if (TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    // Rewards encode items as a flattened tree and represent quantity either by:
                    // - multiple root entries of the same template (common for non-stackable items)
                    // - upd.StackObjectsCount on a single root (stackables, money)
                    // The UI expects a single row with an aggregated amount.
                    var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);

                    foreach (var item in EnumerateRootRewardItems(itemsArr))
                    {
                        var tpl = TryGetStringIgnoreCase(item, "_tpl") ?? TryGetStringIgnoreCase(item, "tpl") ?? "";
                        if (string.IsNullOrWhiteSpace(tpl))
                        {
                            continue;
                        }

                        var count = TryGetStackObjectsCount(item) ?? 1;
                        var label = _displayNameResolver.ItemNameOrTpl(tpl);

                        if (byTpl.TryGetValue(tpl, out var existing))
                        {
                            byTpl[tpl] = (existing.Label, existing.Count + count);
                        }
                        else
                        {
                            byTpl[tpl] = (label, count);
                        }
                    }

                    foreach (var kvp in byTpl)
                    {
                        results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count));
                    }
                }

                continue;
            }

            if (string.Equals(type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase))
            {
                // Prefer the data already embedded in the quest reward (traderId + loyaltyLevel + items[0]._tpl)
                // to avoid leaking raw assort instance ids and to keep formatting deterministic.
                string? itemName = null;
                if (TryGetPropertyIgnoreCase(reward, "items", out var unlockItems) && unlockItems.ValueKind == JsonValueKind.Array)
                {
                    var firstRoot = EnumerateRootRewardItems(unlockItems).FirstOrDefault();
                    if (firstRoot.ValueKind == JsonValueKind.Object)
                    {
                        var tpl = TryGetStringIgnoreCase(firstRoot, "_tpl") ?? TryGetStringIgnoreCase(firstRoot, "tpl");
                        if (!string.IsNullOrWhiteSpace(tpl))
                        {
                            itemName = _displayNameResolver.ItemNameOrTpl(tpl);
                        }
                    }
                }

                var unlockTraderId = TryGetStringIgnoreCase(reward, "traderId")
                    ?? TryGetStringIgnoreCase(reward, "targetTraderId")
                    ?? traderId;
                var traderNick = !string.IsNullOrWhiteSpace(unlockTraderId) ? _traderLocale.GetNickname(unlockTraderId) : null;
                var ll = TryGetIntIgnoreCase(reward, "loyaltyLevel") ?? TryGetIntIgnoreCase(reward, "loyalty") ?? TryGetIntIgnoreCase(reward, "level");

                string label;
                if (!string.IsNullOrWhiteSpace(itemName) && !string.IsNullOrWhiteSpace(traderNick) && ll.HasValue)
                {
                    label = $"Unlock purchase of {itemName} at {traderNick} LL{ll.Value}";
                }
                else if (!string.IsNullOrWhiteSpace(itemName))
                {
                    // Best-effort fallback: still show a human label, but never show raw ids.
                    label = $"Unlock purchase of {itemName}";
                }
                else
                {
                    label = "Assortment unlock";
                }

                results.Add(new QuestRewardDto("AssortmentUnlock", label, null));
                continue;
            }

            if (string.Equals(type, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "Customization", StringComparison.OrdinalIgnoreCase))
            {
                var customizationId = TryGetStringIgnoreCase(reward, "target")
                    ?? TryGetStringIgnoreCase(reward, "id")
                    ?? TryGetStringIgnoreCase(reward, "customizationId")
                    ?? string.Empty;

                var label = string.IsNullOrWhiteSpace(customizationId)
                    ? "Customization"
                    : _displayNameResolver.CustomizationNameOrId(customizationId);

                results.Add(new QuestRewardDto("CustomizationDirect", label, null));
                continue;
            }

            if (string.Equals(type, "Achievement", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "AchievementUnlock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "UnlockAchievement", StringComparison.OrdinalIgnoreCase))
            {
                // Some reward payloads use "achievementId" (or similar) for the actual achievement,
                // while "id" may be the reward entry id (not localizable). Prefer the achievement-specific fields.
                var achievementId = TryGetStringIgnoreCase(reward, "achievementId")
                    ?? TryGetStringIgnoreCase(reward, "achievement")
                    ?? TryGetStringIgnoreCase(reward, "target")
                    ?? TryGetStringIgnoreCase(reward, "id")
                    ?? string.Empty;

                var label = string.IsNullOrWhiteSpace(achievementId)
                    ? "Achievement"
                    : $"Unlock achievement {_displayNameResolver.AchievementNameOrId(achievementId)}";

                results.Add(new QuestRewardDto("Achievement", label, null));
                continue;
            }

            // Fallback: emit a best-effort label so the UI doesn't show "(None)".
            var fallbackLabel = TryGetStringIgnoreCase(reward, "target") ?? TryGetStringIgnoreCase(reward, "id") ?? type;
            results.Add(new QuestRewardDto(type, fallbackLabel, TryGetIntIgnoreCase(reward, "value")));
        }

        return results;

        static System.Collections.Generic.IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
        {
            // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
            foreach (var item in itemsArr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentIdEl)
                    && parentIdEl.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(parentIdEl.GetString());

                if (!hasParent)
                {
                    yield return item;
                }
            }
        }

        static int? TryGetStackObjectsCount(JsonElement item)
        {
            if (!TryGetPropertyIgnoreCase(item, "upd", out var upd) || upd.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            // Common shape: upd.StackObjectsCount
            return TryGetIntIgnoreCase(upd, "StackObjectsCount") ?? TryGetIntIgnoreCase(upd, "stackObjectsCount");
        }

        static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                value = default;
                return false;
            }

            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }

            foreach (var p in obj.EnumerateObject())
            {
                if (string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        static string? TryGetStringIgnoreCase(JsonElement obj, string name)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var v))
            {
                return null;
            }

            return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        static int? TryGetIntIgnoreCase(JsonElement obj, string name)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var v))
            {
                return null;
            }

            return v.ValueKind switch
            {
                JsonValueKind.Number => v.TryGetInt32(out var i) ? i : (v.TryGetDouble(out var d) ? (int)System.Math.Round(d) : null),
                JsonValueKind.String => int.TryParse(v.GetString(), out var si) ? si : null,
                _ => null
            };
        }

        static double? TryGetDoubleIgnoreCase(JsonElement obj, string name)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var v))
            {
                return null;
            }

            return v.ValueKind switch
            {
                JsonValueKind.Number => v.TryGetDouble(out var d) ? d : null,
                JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : null,
                _ => null
            };
        }
    }



    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetStringIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static int? TryGetIntIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt32(out var i) ? i : (v.TryGetDouble(out var d) ? (int)Math.Round(d) : null),
            JsonValueKind.String => int.TryParse(v.GetString(), out var si) ? si : null,
            _ => null
        };
    }

    private static double? TryGetDoubleIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetDouble(out var d) ? d : null,
            JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : null,
            _ => null
        };
    }

    private static int? TryGetStackObjectsCount(JsonElement item)
    {
        if (!TryGetPropertyIgnoreCase(item, "upd", out var upd) || upd.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return TryGetIntIgnoreCase(upd, "StackObjectsCount") ?? TryGetIntIgnoreCase(upd, "stackObjectsCount");
    }

    private static IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
    {
        // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
        foreach (var item in itemsArr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentIdEl)
                && parentIdEl.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(parentIdEl.GetString());

            if (!hasParent)
            {
                yield return item;
            }
        }
    }

    private IReadOnlyList<QuestRewardDto> ExtractQuestStartedItemRewards(string questId, string? traderId, SptQuest quest)
    {
        JsonElement questJson;
        try
        {
            questJson = SerializeToJsonElement(quest);
        }
        catch
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(rewardsObj, "Started", out var startedArr) || startedArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);

        foreach (var reward in startedArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetStringIgnoreCase(reward, "type") ?? "";
            if (!string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) || itemsArr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in EnumerateRootRewardItems(itemsArr))
            {
                var tpl = TryGetStringIgnoreCase(item, "_tpl") ?? TryGetStringIgnoreCase(item, "tpl") ?? "";
                if (string.IsNullOrWhiteSpace(tpl))
                {
                    continue;
                }

                var count = TryGetStackObjectsCount(item) ?? 1;
                var label = _displayNameResolver.ItemNameOrTpl(tpl);

                if (byTpl.TryGetValue(tpl, out var existing))
                {
                    byTpl[tpl] = (existing.Label, existing.Count + count);
                }
                else
                {
                    byTpl[tpl] = (label, count);
                }
            }

            foreach (var kvp in byTpl)
            {
                results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count));
            }
        }

        return results;

        static System.Collections.Generic.IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
        {
            // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
            foreach (var item in itemsArr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentId) &&
                    parentId.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(parentId.GetString());

                if (!hasParent)
                {
                    yield return item;
                }
            }
        }
    }

    private IReadOnlyList<QuestRewardDto> ExtractQuestFailRewards(string questId, string? traderId, SptQuest quest)
    {
        JsonElement questJson;
        try
        {
            questJson = SerializeToJsonElement(quest);
        }
        catch
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(questJson, "rewards", out var rewardsObj) || rewardsObj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<QuestRewardDto>();
        }

        if (!TryGetPropertyIgnoreCase(rewardsObj, "Fail", out var failArr) || failArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var results = new List<QuestRewardDto>(4);

        foreach (var reward in failArr.EnumerateArray())
        {
            if (reward.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetStringIgnoreCase(reward, "type") ?? "";
            if (string.IsNullOrWhiteSpace(type))
            {
                type = "Unknown";
            }

            if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
            {
                var amt = TryGetIntIgnoreCase(reward, "value") ?? TryGetIntIgnoreCase(reward, "Value");
                results.Add(new QuestRewardDto("Experience", "EXP", amt));
                continue;
            }

            if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
            {
                var targetTraderId = TryGetStringIgnoreCase(reward, "target") ?? traderId;
                var nick = !string.IsNullOrWhiteSpace(targetTraderId) ? _traderLocale.GetNickname(targetTraderId) : null;
                var v = TryGetDoubleIgnoreCase(reward, "value");
                var label = nick is null ? "Trader Rep" : $"{nick} Rep";
                if (v.HasValue)
                {
                    var sign = v.Value >= 0 ? "+" : "";
                    label = $"{label} {sign}{v.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}";
                }

                results.Add(new QuestRewardDto("TraderStanding", label, null));
                continue;
            }

            if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
            {
                if (TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) && itemsArr.ValueKind == JsonValueKind.Array)
                {
                    var byTpl = new Dictionary<string, (string Label, int Count)>(StringComparer.OrdinalIgnoreCase);

                    foreach (var item in EnumerateRootRewardItems(itemsArr))
                    {
                        var tpl = TryGetStringIgnoreCase(item, "_tpl") ?? TryGetStringIgnoreCase(item, "tpl") ?? "";
                        if (string.IsNullOrWhiteSpace(tpl))
                        {
                            continue;
                        }

                        var count = TryGetStackObjectsCount(item) ?? 1;
                        var label = _displayNameResolver.ItemNameOrTpl(tpl);

                        if (byTpl.TryGetValue(tpl, out var existing))
                        {
                            byTpl[tpl] = (existing.Label, existing.Count + count);
                        }
                        else
                        {
                            byTpl[tpl] = (label, count);
                        }
                    }

                    foreach (var kvp in byTpl)
                    {
                        results.Add(new QuestRewardDto("Item", kvp.Value.Label, kvp.Value.Count));
                    }
                }

                continue;
            }

            // Fallback: preserve a deterministic label.
            var fallbackLabel = TryGetStringIgnoreCase(reward, "label") ?? TryGetStringIgnoreCase(reward, "target") ?? TryGetStringIgnoreCase(reward, "id") ?? type;
            results.Add(new QuestRewardDto(type, fallbackLabel, TryGetIntIgnoreCase(reward, "value")));
        }

        return results;

        static System.Collections.Generic.IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
        {
            // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
            foreach (var item in itemsArr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentId) &&
                    parentId.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(parentId.GetString());

                if (!hasParent)
                {
                    yield return item;
                }
            }
        }
    }


    private IReadOnlyList<QuestLinkDto> ExtractQuestLinks(
        string questId,
        IReadOnlyList<object?> startConditions,
        IReadOnlyList<object?> failConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        var links = new List<QuestLinkDto>();
        var dedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLink(string kind, string targetQuestId, IReadOnlyList<int>? statuses)
        {
            if (string.IsNullOrWhiteSpace(targetQuestId))
            {
                return;
            }

            // Normalize status ordering for stable dedupe keys and stable client output.
            if (statuses is not null)
            {
                statuses = statuses.OrderBy(s => s).ToArray();
            }

            var key = statuses is null
                ? $"{kind}:{targetQuestId}"
                : $"{kind}:{targetQuestId}:{string.Join(',', statuses)}";

            if (!dedupe.Add(key))
            {
                return;
            }

            links.Add(new QuestLinkDto(kind, targetQuestId.Trim(), statuses));
        }

        foreach (var root in SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start"))
        {
            ScanForQuestLinks(root, kind: QuestLinkKinds.Prerequisite, AddLink);
        }

        foreach (var root in SafeSerializeConditionRoots(failConditions, unknownConditionTypes, questId, "fail"))
        {
            ScanForQuestLinks(root, kind: QuestLinkKinds.FailsWhenTargetStatus, AddLink);
        }

        // Stable ordering for client diffing.
        return links
            .OrderBy(l => l.Kind, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.TargetQuestId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.TargetStatuses is null ? string.Empty : string.Join(',', l.TargetStatuses), StringComparer.Ordinal)
            .ToList();
    }

    private IEnumerable<JsonElement> SafeSerializeConditionRoots(
        IReadOnlyList<object?> conditions,
        Dictionary<string, int> unknownConditionTypes,
        string questId,
        string category)
    {
        _ = unknownConditionTypes; // retained for signature compatibility; serialization is now fail-fast.

        if (conditions.Count == 0)
        {
            return Array.Empty<JsonElement>();
        }

        var results = new List<JsonElement>(conditions.Count);

        foreach (var cond in conditions)
        {
            if (cond is null)
            {
                throw new QuestDataBoundsException(
                    message: $"Quest {questId} has null {category} condition root.",
                    questId: questId,
                    category: category);
            }

            try
            {
                results.Add(SerializeToJsonElement(cond));
            }
            catch (Exception ex)
            {
                var typeName = cond.GetType().FullName ?? "<unknown>";
                throw new QuestDataBoundsException(
                    message: $"Failed to serialize {category} condition ({typeName}) for quest {questId}.",
                    questId: questId,
                    category: category,
                    innerException: ex);
            }
        }

        return results;
    }

    private static void ScanForQuestLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
    {
        // Walk the JSON payload looking for condition objects where conditionType == "Quest".
        // Recurse over all properties/arrays to tolerate modded shapes.
        if (element.ValueKind == JsonValueKind.Object)
        {
            string? conditionType = null;
            if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
            {
                conditionType = ct.GetString();
            }

            if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                // SPT quest conditions normally use a scalar "target" questId, but some packs emit an array of questIds.
                // Treat both shapes as strict/authoritative and emit one link per target questId.
                var targetQuestIds = new List<string>(capacity: 1);
                if (element.TryGetProperty("target", out var target))
                {
                    if (target.ValueKind == JsonValueKind.String)
                    {
                        var s = target.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            targetQuestIds.Add(s);
                        }
                    }
                    else if (target.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in target.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.String)
                            {
                                continue;
                            }

                            var s = item.GetString();
                            if (!string.IsNullOrWhiteSpace(s))
                            {
                                targetQuestIds.Add(s);
                            }
                        }
                    }
                }

                IReadOnlyList<int>? statuses = null;
                if (element.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<int>();
                    foreach (var v in st.EnumerateArray())
                    {
                        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
                        {
                            list.Add(i);
                        }
                    }

                    if (list.Count > 0)
                    {
                        statuses = list;
                    }
                }

                if (targetQuestIds.Count > 0)
                {
                    foreach (var t in targetQuestIds)
                    {
                        emit(kind, t, statuses);
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                ScanForQuestLinks(prop.Value, kind, emit);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                ScanForQuestLinks(item, kind, emit);
            }
        }
    }

    private (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
        string questId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        int? maxMin = null;
        int? maxMax = null;

        void Consider(int minSeconds, int maxSeconds)
        {
            if (minSeconds < 0)
            {
                return;
            }

            maxMin = maxMin.HasValue ? Math.Max(maxMin.Value, minSeconds) : minSeconds;
            maxMax = maxMax.HasValue ? Math.Max(maxMax.Value, maxSeconds) : maxSeconds;
        }

        foreach (var root in SafeSerializeConditionRoots(startConditions, unknownConditionTypes, questId, "start"))
        {
            ScanForAcceptDelayRanges(root, Consider);
        }

        return (maxMin, maxMax);
    }

    private static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
    {
        static bool TryGetInt(JsonElement e, out int value)
        {
            value = 0;
            if (e.ValueKind == JsonValueKind.Number)
            {
                if (e.TryGetInt32(out value))
                {
                    return true;
                }

                // Some packs may emit floats; coerce deterministically.
                if (e.TryGetDouble(out var d))
                {
                    value = (int)Math.Round(d);
                    return true;
                }

                return false;
            }

            if (e.ValueKind == JsonValueKind.String)
            {
                var s = e.GetString();
                return int.TryParse(s, out value);
            }

            return false;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            string? conditionType = null;
            if (element.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
            {
                conditionType = ct.GetString();
            }

            if (conditionType is not null && conditionType.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                if (element.TryGetProperty("availableAfter", out var aa) && TryGetInt(aa, out var availableAfterSeconds))
                {
                    var dispersionSeconds = 0;
                    if (element.TryGetProperty("dispersion", out var ds) && TryGetInt(ds, out var d))
                    {
                        dispersionSeconds = d;
                    }

                    var minSeconds = availableAfterSeconds;
                    var maxSeconds = availableAfterSeconds + Math.Max(0, dispersionSeconds);
                    emit(minSeconds, maxSeconds);
                }
            }

            // Recurse into all properties to tolerate modded shapes.
            foreach (var prop in element.EnumerateObject())
            {
                ScanForAcceptDelayRanges(prop.Value, emit);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                ScanForAcceptDelayRanges(item, emit);
            }
        }
    }

    private IReadOnlyList<QuestIndexObjectiveDto> FinalizeObjectives(
        string questId,
        string? dbLocation,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        MapCatalog? catalog,
        MapResolutionCounters counters)
    {
        if (objectives.Count == 0)
        {
            return objectives;
        }

        var finalized = new List<QuestIndexObjectiveDto>(objectives.Count);



        // Preserve the DB array order for objective roots (AvailableForFinish order).
        // We do this in two phases so ExitStatus can infer map scope from prerequisite gating.
        var provisionalObjectives = new List<(QuestIndexObjectiveDto Objective, List<QuestIndexObjectiveLeafDto> Leaves)>(objectives.Count);

        QuestIndexObjectiveLeafDto ApplyQuestItemHints(QuestIndexObjectiveLeafDto l)
        {
            if (l.RequiredItems is null || l.RequiredItems.Count == 0)
            {
                return l;
            }

            // Mark item requirements that exclusively target quest items.
            // This drives:
            //  - zone-catalog harvesting (type=item, questItem=true),
            //  - leaving Find/Handover map resolution unresolved until manually curated, and
            //  - excluding quest items from the Progress → Items tab.
            var updatedReqs = new List<QuestItemRequirementDto>(l.RequiredItems.Count);
            var anyQuestItemReq = false;
            string? singleQuestItemTpl = null;

            foreach (var req in l.RequiredItems)
            {
                if (req is null || req.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
                {
                    continue;
                }

                var allQuestItems = true;
                for (var i = 0; i < req.TargetItemTpls.Count; i++)
                {
                    var tpl = req.TargetItemTpls[i];
                    if (!_displayNameResolver.IsQuestItemTpl(tpl))
                    {
                        allQuestItems = false;
                        break;
                    }
                }

                var updatedReq = req with { IsQuestItem = allQuestItems ? true : null };
                updatedReqs.Add(updatedReq);

                if (allQuestItems)
                {
                    anyQuestItemReq = true;

                    // Only provide a resolution token when the requirement is unambiguous.
                    if (req.TargetItemTpls.Count == 1)
                    {
                        singleQuestItemTpl ??= req.TargetItemTpls[0];
                    }
                    else
                    {
                        // Multiple quest-item candidates: do not choose a token automatically.
                        singleQuestItemTpl = null;
                    }
                }
            }

            var updatedLeaf = l with { RequiredItems = updatedReqs };

            if (!anyQuestItemReq || string.IsNullOrWhiteSpace(singleQuestItemTpl))
            {
                return updatedLeaf;
            }

            // Only use the item tpl as a "zone token" for item-acquisition leaves.
            // Do NOT attach quest-item tpl tokens to hand-in leaves; they would inherit the find location
            // and incorrectly show a concrete map for turn-in objectives.
            var t = (updatedLeaf.ConditionType ?? string.Empty).Trim();
            if (t.Equals("FindItem", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("CollectItem", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(updatedLeaf.ZoneId))
                {
                    updatedLeaf = updatedLeaf with { ZoneId = singleQuestItemTpl };
                }
            }

            return updatedLeaf;
        }


        // Phase 1: resolve each leaf independently.
        foreach (var objective in objectives)
        {
            var provisional = new List<QuestIndexObjectiveLeafDto>(objective.Leaves.Count);

            foreach (var leaf in objective.Leaves)
            {
                // Propagate quest-level location scope into leaves that do not already carry a location hint.
                // Some quests use MongoId-style location values; MapIdentityRegistry will canonicalize later.
                var leafForResolution = ApplyQuestItemHints(leaf);

                if (string.IsNullOrWhiteSpace(leafForResolution.LocationId) &&
                    !string.IsNullOrWhiteSpace(dbLocation) &&
                    !dbLocation.Equals("any", StringComparison.OrdinalIgnoreCase))
                {
                    leafForResolution = leafForResolution with { LocationId = dbLocation };
                }

                var map = _objectiveMapAssigner.ResolveMap(questId, leafForResolution);
                var objectiveId = $"{questId}:{leafForResolution.ConditionId}";

                map = NormalizeMapRef(map);
                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : (map.Source != MapSource.Unresolved && map.Source != MapSource.CatalogUnavailable
                        ? ObjectiveResolutionState.Resolved
                        : ObjectiveResolutionState.Unresolved);

                provisional.Add(leafForResolution with
                {
                    ObjectiveId = objectiveId,
                    Map = map,
                    Resolution = resolution,
                });
            }

            provisionalObjectives.Add((objective, provisional));
        }

        // Build a prerequisite lookup for this quest: conditionId -> resolved map.
        // This lets ExitStatus inherit location scope from its CompleteCondition gating.
        var mapByConditionId = new Dictionary<string, MapRefDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var (objective, leaves) in provisionalObjectives)
        {
            foreach (var leaf in leaves)
            {
                if (string.IsNullOrWhiteSpace(leaf.ConditionId) || leaf.Map is null)
                {
                    continue;
                }

                // First-come wins deterministically (flattener traversal + root ordering).
                if (!mapByConditionId.ContainsKey(leaf.ConditionId))
                {
                    mapByConditionId[leaf.ConditionId] = leaf.Map;
                }
            }
        }

        // Phase 1.5: parent-scope inference for tokenless child leaves.
        // Some quest structures (notably VisitPlace) omit any zone/location hint and rely on being grouped under
        // a parent condition that DOES carry a zone/location. When the leaf has a parentId and the parent resolved
        // deterministically (single or multiple maps), inherit that scope.
        for (var i = 0; i < provisionalObjectives.Count; i++)
        {
            var (objective, leaves) = provisionalObjectives[i];
            var updated = new List<QuestIndexObjectiveLeafDto>(leaves.Count);
            var changed = false;

            foreach (var leaf in leaves)
            {
                if (leaf.Map is null ||
                    (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable) ||
                    string.IsNullOrWhiteSpace(leaf.ParentId))
                {
                    updated.Add(leaf);
                    continue;
                }

                if (!mapByConditionId.TryGetValue(leaf.ParentId, out var parentMap))
                {
                    updated.Add(leaf);
                    continue;
                }

                if (parentMap.Source == MapSource.Unresolved || parentMap.Source == MapSource.CatalogUnavailable)
                {
                    updated.Add(leaf);
                    continue;
                }

                // Preserve multiple-map payloads, but mark the source as inference.
                var inferred = parentMap.Source == MapSource.MultipleMaps
                    ? parentMap with { Source = MapSource.SiblingInference }
                    : NormalizeMapRef(new MapRefDto(parentMap.Id, null, MapSource.SiblingInference));

                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : ObjectiveResolutionState.Resolved;

                updated.Add(leaf with { Map = inferred, Resolution = resolution });
                changed = true;
            }

            if (changed)
            {
                provisionalObjectives[i] = (objective, updated);
            }
        }

        // Build a quest-level eligible map set from any explicit multi-map hints.
        // The quest DB frequently expresses "eligible maps" as a Location.target list under one CounterCreator
        // objective (often paired with HealthEffect), while other objectives in the same quest omit a location hint.
        // ConditionFlattener collapses list-valued targets into comma-delimited strings and stores them in LocationId
        // for CounterCreator leaves; therefore, we must harvest eligible maps from both:
        //  1) explicit Location leaves (when present), and
        //  2) any comma-delimited LocationId hints that expand to multiple concrete maps.
        var eligibleMapIds = new List<string>();

        static void AddEligibleMapsFromCommaList(string commaList, List<string> sink)
        {
            if (string.IsNullOrWhiteSpace(commaList))
            {
                return;
            }

            var canonicalIds = new List<string>();
            foreach (var raw in commaList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                if (string.IsNullOrWhiteSpace(c))
                {
                    continue;
                }

                if (!canonicalIds.Contains(c, StringComparer.OrdinalIgnoreCase))
                {
                    canonicalIds.Add(c);
                }
            }

            if (canonicalIds.Count < 3)
            {
                return;
            }

            foreach (var id in canonicalIds)
            {
                if (!sink.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    sink.Add(id);
                }
            }
        }

        foreach (var (_, leaves) in provisionalObjectives)
        {
            foreach (var leaf in leaves)
            {
                if (leaf.Map is not null &&
                    string.Equals(leaf.ConditionType, "Location", StringComparison.OrdinalIgnoreCase) &&
                    leaf.Map.Source == MapSource.MultipleMaps &&
                    leaf.Map.Ids is not null &&
                    leaf.Map.Ids.Count >= 3)
                {
                    foreach (var id in leaf.Map.Ids)
                    {
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        if (!eligibleMapIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                        {
                            eligibleMapIds.Add(id);
                        }
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(leaf.LocationId) && leaf.LocationId.Contains(",", StringComparison.Ordinal))
                {
                    AddEligibleMapsFromCommaList(leaf.LocationId, eligibleMapIds);
                }
            }
        }

        MapRefDto? eligibleMapRef = null;
        if (eligibleMapIds.Count >= 3)
        {
            var names = eligibleMapIds
                .Select(id => _mapLocale.GetDisplayName(id) ?? id)
                .ToList();

            eligibleMapRef = new MapRefDto(
                Id: null,
                Name: null,
                Source: MapSource.MultipleMaps,
                Ids: eligibleMapIds,
                Names: names);
        }

        // Pre-compute a simple per-objective "scope" for sequence inference.
        // If an objective has exactly one concrete map id across its leaves (excluding unresolved and synthetic ids), use it.
        // Otherwise, it does not contribute a deterministic scope.
        var objectiveScopeIds = new List<string?>(provisionalObjectives.Count);
        foreach (var (_, leaves) in provisionalObjectives)
        {
            var ids = leaves
                .Select(l => l.Map?.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Where(id => !string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            objectiveScopeIds.Add(ids.Count == 1 ? ids[0] : null);
        }

        // Phase 2: ExitStatus needs special location inference.
        // 1) If paired with ExitName, resolve the ExitName via quest-zones exit entries.
        // 2) Otherwise, infer from the (unique) resolved map of other sibling leaves in the same objective.
        // 3) Otherwise, if ExitStatus is gated by CompleteCondition(target), infer from the (unique) resolved map
        //    of its prerequisite targets.

        for (var objectiveIndex = 0; objectiveIndex < provisionalObjectives.Count; objectiveIndex++)
        {
            var (objective, provisional) = provisionalObjectives[objectiveIndex];

            var exitNameCandidates = provisional
                .Where(l => string.Equals(l.ConditionType, "ExitName", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.ExitName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var siblingResolvedMapIds = provisional
                .Where(l => !string.Equals(l.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Map?.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(provisional.Count);

            foreach (var leaf in provisional)
            {
                if (!string.Equals(leaf.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase) || leaf.Map is null)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                if (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                // Prefer explicit exitName on the leaf, otherwise use the paired ExitName if unambiguous.
                var exitName = !string.IsNullOrWhiteSpace(leaf.ExitName)
                    ? leaf.ExitName
                    : (exitNameCandidates.Count == 1 ? exitNameCandidates[0] : null);

                MapRefDto? inferred = null;


                if (!string.IsNullOrWhiteSpace(exitName))
                {
                    var exfilMap = _objectiveMapAssigner.ResolveMap(
                        questId,
                        leaf with { ConditionType = "ExitName", Target = exitName, ExitName = exitName });

                    if (exfilMap.Source != MapSource.Unresolved && exfilMap.Source != MapSource.CatalogUnavailable)
                    {
                        inferred = NormalizeMapRef(exfilMap);
                    }
                }

                if (inferred is null && siblingResolvedMapIds.Count == 1)
                {
                    inferred = NormalizeMapRef(new MapRefDto(siblingResolvedMapIds[0], null, MapSource.SiblingInference));
                }
                else
                {
                    // Prerequisite inference: if gated by CompleteCondition(target), inherit the unique prerequisite map.
                    var gatedBy = leaf.VisibilityConditionTargets ?? Array.Empty<string>();
                    if (gatedBy.Count > 0)
                    {
                        MapRefDto? candidate = null;

                        foreach (var targetId in gatedBy)
                        {
                            if (string.IsNullOrWhiteSpace(targetId))
                            {
                                continue;
                            }

                            if (!mapByConditionId.TryGetValue(targetId, out var targetMap))
                            {
                                continue;
                            }

                            if (targetMap.Source == MapSource.Unresolved || targetMap.Source == MapSource.CatalogUnavailable)
                            {
                                continue;
                            }

                            if (candidate is null)
                            {
                                candidate = targetMap;
                                continue;
                            }

                            // Require the prerequisite maps to collapse to a single deterministic candidate.
                            var sameSingle = !string.IsNullOrWhiteSpace(candidate.Id) &&
                                             !string.IsNullOrWhiteSpace(targetMap.Id) &&
                                             string.Equals(candidate.Id, targetMap.Id, StringComparison.OrdinalIgnoreCase);

                            var sameMultiple = candidate.Source == MapSource.MultipleMaps &&
                                               targetMap.Source == MapSource.MultipleMaps &&
                                               candidate.Ids is not null && targetMap.Ids is not null &&
                                               candidate.Ids.SequenceEqual(targetMap.Ids, StringComparer.OrdinalIgnoreCase);

                            if (sameSingle || sameMultiple)
                            {
                                continue;
                            }

                            candidate = null;
                            break;
                        }

                        if (candidate is not null)
                        {
                            inferred = candidate.Source == MapSource.MultipleMaps
                                ? candidate with { Source = MapSource.SiblingInference }
                                : NormalizeMapRef(new MapRefDto(candidate.Id, null, MapSource.SiblingInference));
                        }
                    }

                    // Sequence inference: if an ExitStatus objective is surrounded by location-scoped objectives,
                    // inherit the nearest (prefer forward) concrete map scope.
                    if (inferred is null)
                    {
                        for (var d = 1; d < objectiveScopeIds.Count; d++)
                        {
                            var forward = objectiveIndex + d;
                            if (forward < objectiveScopeIds.Count && objectiveScopeIds[forward] is not null)
                            {
                                inferred = NormalizeMapRef(new MapRefDto(objectiveScopeIds[forward], null, MapSource.SiblingInference));
                                break;
                            }

                            var back = objectiveIndex - d;
                            if (back >= 0 && objectiveScopeIds[back] is not null)
                            {
                                inferred = NormalizeMapRef(new MapRefDto(objectiveScopeIds[back], null, MapSource.SiblingInference));
                                break;
                            }
                        }
                    }

                    // Eligible map allow-list inference: apply a quest-level location allow-list when present.
                    if (inferred is null && eligibleMapRef is not null)
                    {
                        inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                    }
                }

                // Sequence inference: if no other deterministic hints exist, infer from the nearest objective
                // in this quest that resolved to exactly one concrete map.
                // Prefer the closest objective by index distance, scanning outward.
                if (inferred is null)
                {
                    for (var distance = 1; distance < provisionalObjectives.Count; distance++)
                    {
                        var prior = objectiveIndex - distance;
                        var next = objectiveIndex + distance;

                        string? scope = null;
                        if (next < objectiveScopeIds.Count)
                        {
                            scope = objectiveScopeIds[next];
                        }

                        if (scope is null && prior >= 0)
                        {
                            scope = objectiveScopeIds[prior];
                        }

                        if (!string.IsNullOrWhiteSpace(scope))
                        {
                            inferred = NormalizeMapRef(new MapRefDto(scope, null, MapSource.SiblingInference));
                            break;
                        }
                    }
                }

                // Eligible-map inference: if the quest provides an explicit multi-map allow-list and the
                // ExitStatus objective has no map hint, scope it to that allow-list.
                if (inferred is null && eligibleMapRef is not null)
                {
                    inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                }

                // Final fallback: some quests intentionally allow extracting from *any* map (no ExitName/Location/InZone
                // hints, no prerequisite gating, and no other deterministic map-scoped objectives).
                // In those cases, leaving ExitStatus as Unresolved is misleading; treat it as the synthetic
                // Any Location map.
                //
                // IMPORTANT: Only apply this when the quest itself provides no deterministic concrete map scope.
                // If the quest has other map-scoped objectives, keep ExitStatus unresolved so the UI continues
                // to surface missing inference/mapping rather than silently broadening the scope.
                if (inferred is null)
                {
                    var questHasAnyDeterministicMapScope = objectiveScopeIds.Any(id => !string.IsNullOrWhiteSpace(id));
                    if (!questHasAnyDeterministicMapScope)
                    {
                        inferred = ObjectiveMapTables.AnyLocation() with { Source = MapSource.RuleBased };
                    }
                }

                if (inferred is null)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : ObjectiveResolutionState.Resolved;

                var updated = leaf with
                {
                    Map = inferred,
                    Resolution = resolution,
                };

                counters.Observe(updated);
                updatedLeaves.Add(updated);
            }

            // After maps + locale texts are finalized, observe quest zone tokens (no inference).
            foreach (var leaf in updatedLeaves)
            {
                ObserveQuestZones(questId: questId, leaf: leaf);
            }

            // Preserve flattener traversal order for leaves (fixed schema container traversal).
            finalized.Add(objective with { Leaves = updatedLeaves });
        }

        return finalized;
    }



    private List<QuestIndexQuestDto> ReapplyZoneAssignmentsForUnresolvedLeaves(
        List<QuestIndexQuestDto> quests,
        MapCatalog? mapCatalog)
    {
        // Deterministic traversal; only updates leaves that are currently unresolved AND have a zone token
        // that now resolves via the quest-zones catalog.
        var updatedQuests = new List<QuestIndexQuestDto>(quests.Count);

        foreach (var quest in quests)
        {
            var questObjectivesChanged = false;
            var updatedObjectives = new List<QuestIndexObjectiveDto>(quest.Objectives.Count);

            foreach (var objective in quest.Objectives)
            {
                var leavesChanged = false;
                var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(objective.Leaves.Count);

                foreach (var leaf in objective.Leaves)
                {
                    // Only recheck leaves that are still unresolved.
                    // Treat "Any Location" as unresolved for this pass: CounterCreator objectives frequently
                    // collapse to a Kills leaf that is initially mapped to AnyLocation, but still carries a
                    // zone token (InZone/VisitPlace sibling) that can be deterministically resolved via the
                    // quest-zones catalog.
                    if (leaf.Map?.Id is not null &&
                        !string.Equals(leaf.Map.Id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                    {
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    var conditionType = (leaf.ConditionType ?? string.Empty).Trim();
                    if (conditionType.Length == 0)
                    {
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    // Extract the same zone token sources we harvest for the zone catalog.
                    string? token = conditionType switch
                    {
                        "ConditionZone" => leaf.ZoneId,
                        "ConditionInZone" => leaf.ZoneId,
                        "InZone" => leaf.ZoneId,
                        "PlaceBeacon" => leaf.ZoneId,
                        "PlaceItem" => leaf.ZoneId,
                        "Mark" => leaf.ZoneId,
                        "LeaveItemAtLocation" => leaf.ZoneId,
                        "FindItem" => leaf.ZoneId,
                        "HandoverItem" => leaf.ZoneId,
                        "handOverItem" => leaf.ZoneId,
                        "HandOverItem" => leaf.ZoneId,
                        "CollectItem" => leaf.ZoneId,
                        "ItemHandover" => leaf.ZoneId,
                        "ItemDelivery" => leaf.ZoneId,
                        "VisitPlace" => leaf.Target,
                        "ExitName" => leaf.ExitName ?? leaf.Target,
                        "ExitStatus" => leaf.ExitName ?? leaf.Target,
                        _ => null
                    };

                    if (string.IsNullOrWhiteSpace(token))
                    {
                        // Fallback: CounterCreator flattening often emits a Kills leaf while still carrying
                        // ZoneId from an InZone sibling.
                        token = leaf.ZoneId;
                    }

                    if (string.IsNullOrWhiteSpace(token))
                    {
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    // ConditionFlattener may pack multiple zoneIds into a comma-delimited string.
                    // If any token resolves, we apply the first resolved map deterministically by token order.
                    string? resolvedMapId = null;
                    foreach (var raw in token.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var t = raw.Trim();
                        if (t.Length == 0)
                        {
                            continue;
                        }

                        var mapId = _questZoneCatalogFile.TryResolveMapId(t);
                        if (!string.IsNullOrWhiteSpace(mapId))
                        {
                            resolvedMapId = mapId;
                            break;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(resolvedMapId))
                    {
                        updatedLeaves.Add(leaf);
                        continue;
                    }

                    var normalized = NormalizeMapRef(new MapRefDto(resolvedMapId, null, MapSource.ZoneId));

                    var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(conditionType);
                    var resolution = !isKnown ? ObjectiveResolutionState.Unknown : ObjectiveResolutionState.Resolved;

                    var updatedLeaf = leaf with
                    {
                        Map = normalized,
                        Resolution = resolution
                    };

                    leavesChanged = true;
                    updatedLeaves.Add(updatedLeaf);
                }

                if (leavesChanged)
                {
                    questObjectivesChanged = true;
                    updatedObjectives.Add(objective with { Leaves = updatedLeaves });
                }
                else
                {
                    updatedObjectives.Add(objective);
                }
            }

            if (questObjectivesChanged)
            {
                updatedQuests.Add(quest with { Objectives = updatedObjectives });
            }
            else
            {
                updatedQuests.Add(quest);
            }
        }

        return updatedQuests;
    }

    private void ObserveQuestZones(string questId, QuestIndexObjectiveLeafDto leaf)
    {
        // Runtime quest-zone catalog mutation is intentionally disabled.
    }


    private IReadOnlyList<QuestIndexObjectiveDto> PopulateObjectiveTexts(
        string questId,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        IReadOnlyDictionary<string, string?> questNameHintsById)
    {
        if (objectives.Count == 0)
            return objectives;

        var updatedObjectives = new List<QuestIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(obj.Leaves.Count);
            foreach (var leaf in obj.Leaves)
            {

                // Prefer leaf condition locale, then fall back to the root condition locale.
                // Many composite/counter shapes store the human-readable string on the root node, not the leaf.
                var (localeKey, text) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(leaf.ConditionId);

                if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(obj.RootConditionId))
                {
                    var (rootKey, rootText) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(obj.RootConditionId);
                    if (!string.IsNullOrWhiteSpace(rootText))
                    {
                        localeKey = rootKey;
                        text = rootText;
                    }
                }

                if (string.IsNullOrWhiteSpace(text) &&
                    string.Equals(leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(leaf.Target))
                {
                    var targetQuestId = leaf.Target.Trim();
                    if (questNameHintsById.TryGetValue(targetQuestId, out var targetNameHint))
                    {
                        var targetTitle = _displayNameResolver.QuestNameOrId(targetQuestId, targetNameHint);
                        if (!string.IsNullOrWhiteSpace(targetTitle))
                        {
                            text = targetTitle;
                        }
                    }
                }

                updatedLeaves.Add(leaf with
                {
                    ObjectiveLocaleKey = localeKey ?? leaf.ObjectiveLocaleKey,
                    ObjectiveText = text ?? leaf.ObjectiveText
                });
            }

            updatedObjectives.Add(obj with { Leaves = updatedLeaves });
        }

        return updatedObjectives;
    }

    private IReadOnlyList<QuestIndexObjectiveDto> PopulateObjectiveItemLabels(IReadOnlyList<QuestIndexObjectiveDto> objectives)
    {
        if (objectives.Count == 0)
            return objectives;

        var updatedObjectives = new List<QuestIndexObjectiveDto>(objectives.Count);

        foreach (var obj in objectives)
        {
            if (obj.Leaves.Count == 0)
            {
                updatedObjectives.Add(obj);
                continue;
            }

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(obj.Leaves.Count);

            foreach (var leaf in obj.Leaves)
            {
                if (leaf.RequiredItems is null || leaf.RequiredItems.Count == 0)
                {
                    updatedLeaves.Add(leaf);
                    continue;
                }

                var updatedReqs = leaf.RequiredItems
                    .Select(req =>
                    {
                        if (req.TargetItemTpls.Count == 0)
                            return req;

                        var labels = req.TargetItemTpls
                            .Select(tpl => _displayNameResolver.ItemNameOrTpl(tpl))
                            .ToList();

                        return req with { TargetItemLabels = labels };
                    })
                    .ToList();

                updatedLeaves.Add(leaf with { RequiredItems = updatedReqs });
            }

            updatedObjectives.Add(obj with { Leaves = updatedLeaves });
        }

        return updatedObjectives;
    }

    private sealed class MapResolutionCounters
    {
        private readonly Dictionary<string, int> _unresolvedZones = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _unresolvedLocations = new(StringComparer.OrdinalIgnoreCase);

        public int Resolved { get; private set; }
        public int Unresolved { get; private set; }

        public int ResolvedByLocationId { get; private set; }
        public int ResolvedByZoneId { get; private set; }
        public int ResolvedByAlias { get; private set; }
        public int ResolvedByTarget { get; private set; }

        public void Observe(QuestIndexObjectiveLeafDto leaf)
        {
            var src = leaf.Map?.Source ?? MapSource.Unresolved;

            if (src != MapSource.Unresolved && src != MapSource.CatalogUnavailable)
            {
                Resolved++;
                switch (src)
                {
                    case MapSource.LocationId: ResolvedByLocationId++; break;
                    case MapSource.ZoneId: ResolvedByZoneId++; break;
                    case MapSource.Alias: ResolvedByAlias++; break;
                    case MapSource.Target: ResolvedByTarget++; break;
                }

                return;
            }

            Unresolved++;

            if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
            {
                var z = leaf.ZoneId.Trim();
                _unresolvedZones[z] = _unresolvedZones.TryGetValue(z, out var n) ? n + 1 : 1;
            }

            if (!string.IsNullOrWhiteSpace(leaf.LocationId))
            {
                var l = leaf.LocationId.Trim();
                _unresolvedLocations[l] = _unresolvedLocations.TryGetValue(l, out var n) ? n + 1 : 1;
            }
        }

        public MapResolutionStatsDto ToDto(int topN = 25)
        {
            return new MapResolutionStatsDto(
                ResolvedLeafCount: Resolved,
                UnresolvedLeafCount: Unresolved,
                ResolvedByLocationIdCount: ResolvedByLocationId,
                ResolvedByZoneIdCount: ResolvedByZoneId,
                ResolvedByAliasCount: ResolvedByAlias,
                ResolvedByTargetCount: ResolvedByTarget,
                TopUnresolvedZoneIds: _unresolvedZones
                    .OrderByDescending(kv => kv.Value)
                    .Take(topN)
                    .ToList(),
                TopUnresolvedLocationIds: _unresolvedLocations
                    .OrderByDescending(kv => kv.Value)
                    .Take(topN)
                    .ToList()
            );
        }
    }

    /// <summary>
    /// Serialize a quest condition (SPT runtime object) into a <see cref="JsonElement"/>.
    /// <para>
    /// IMPORTANT: Use SPT's <see cref="JsonUtil"/> rather than <see cref="System.Text.Json.JsonSerializer"/>
    /// so MongoId/ObjectId fields (e.g. <c>id</c>) serialize as their native string representations.
    /// </para>
    /// </summary>
    private JsonElement SerializeToJsonElement(object value)
    {
        var json = _jsonUtil.Serialize(value) ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    internal QuestLocaleDumpDto GetQuestLocalesDump(string questId, bool includeObjectives, bool forceRebuild = false)
    {
        var tree = GetOrBuildTree(forceRebuild);

        if (string.IsNullOrWhiteSpace(questId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        // Gather condition IDs for the quest (from objectives) when requested.
        IReadOnlyList<string> conditionIds = Array.Empty<string>();
        if (includeObjectives)
        {
            var q = tree.Traders
                .SelectMany(t => t.Quests)
                .FirstOrDefault(x => string.Equals(x.QuestId, questId, StringComparison.OrdinalIgnoreCase));

            if (q is not null)
            {
                conditionIds = q.Objectives
                    .Select(o => o.ConditionId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        var entries = _displayNameResolver.DumpQuestLocales(questId, conditionIds);

        return new QuestLocaleDumpDto(
            QuestId: questId,
            Language: "en",
            GeneratedAtUtc: DateTime.UtcNow,
            Entries: entries);
    }

    /// <summary>
    /// Dumps locale entries for a single objective/condition id by first resolving the owning quest id.
    /// </summary>
    public QuestLocaleDumpDto GetObjectiveLocalesDump(string objectiveConditionId, bool forceRebuild = false)
    {
        var tree = GetOrBuildTree(forceRebuild);

        if (string.IsNullOrWhiteSpace(objectiveConditionId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        var owningQuestId = tree.Traders
            .SelectMany(t => t.Quests)
            .SelectMany(q => q.Objectives.Select(o => new { q.QuestId, o.ConditionId }))
            .FirstOrDefault(x => string.Equals(x.ConditionId, objectiveConditionId, StringComparison.OrdinalIgnoreCase))
            ?.QuestId;

        if (string.IsNullOrWhiteSpace(owningQuestId))
        {
            return new QuestLocaleDumpDto(
                QuestId: "",
                Language: "en",
                GeneratedAtUtc: DateTime.UtcNow,
                Entries: Array.Empty<QuestLocaleEntryDto>());
        }

        var entries = _displayNameResolver.DumpQuestLocales(owningQuestId, new[] { objectiveConditionId });

        return new QuestLocaleDumpDto(
            QuestId: owningQuestId,
            Language: "en",
            GeneratedAtUtc: DateTime.UtcNow,
            Entries: entries);
    }


    private static List<QuestIndexQuestDto> ApplyInferredMinLevels(List<QuestIndexQuestDto> quests)
    {
        if (quests.Count == 0)
        {
            return quests;
        }

        // Build prerequisite adjacency: thisQuest -> [targetQuestId...]
        var prereqs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in quests)
        {
            if (string.IsNullOrWhiteSpace(q.QuestId))
            {
                continue;
            }

            var list = new List<string>();
            if (q.Links is not null)
            {
                foreach (var link in q.Links)
                {
                    if (!string.Equals(link.Kind, QuestLinkKinds.Prerequisite, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var target = link.TargetQuestId;
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        continue;
                    }

                    // Avoid duplicates; keep deterministic behavior.
                    if (!list.Contains(target, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(target);
                    }
                }
            }

            prereqs[q.QuestId] = list;
        }

        // Fixpoint compute effective min levels (monotonic non-decreasing).
        var effective = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in quests)
        {
            if (!string.IsNullOrWhiteSpace(q.QuestId))
            {
                effective[q.QuestId] = q.MinLevel;
            }
        }

        var maxIterations = quests.Count + 2;
        for (var iter = 0; iter < maxIterations; iter++)
        {
            var changed = false;

            foreach (var q in quests)
            {
                var id = q.QuestId;
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var prereqMax = (int?)null;
                if (prereqs.TryGetValue(id, out var ps) && ps.Count > 0)
                {
                    foreach (var p in ps)
                    {
                        if (!effective.TryGetValue(p, out var pv) || !pv.HasValue)
                        {
                            continue;
                        }

                        prereqMax = prereqMax.HasValue ? Math.Max(prereqMax.Value, pv.Value) : pv.Value;
                    }
                }

                int? next;
                if (q.MinLevel.HasValue)
                {
                    next = prereqMax.HasValue ? Math.Max(q.MinLevel.Value, prereqMax.Value) : q.MinLevel.Value;
                }
                else
                {
                    next = prereqMax;
                }

                if (effective.TryGetValue(id, out var cur) && cur == next)
                {
                    continue;
                }

                effective[id] = next;
                changed = true;
            }

            if (!changed)
            {
                break;
            }
        }

        // Apply results and default remaining unknowns to level 1.
        var updated = new List<QuestIndexQuestDto>(quests.Count);
        foreach (var q in quests)
        {
            if (string.IsNullOrWhiteSpace(q.QuestId))
            {
                updated.Add(q);
                continue;
            }

            var lvl = effective.TryGetValue(q.QuestId, out var v) ? v : q.MinLevel;
            lvl ??= 1;

            updated.Add(q with { MinLevel = lvl });
        }

        return updated;
    }


    private static int? ExtractMinLevel(string questId, string questName, IReadOnlyList<SptQuestCondition> startConditions, List<MinLevelAnomalyDto> anomalies)
    {
        if (startConditions is null || startConditions.Count == 0)
        {
            return null;
        }

        int? minLevel = null;

        foreach (var cond in startConditions)
        {
            if (cond is null)
            {
                continue;
            }

            if (!string.Equals(cond.ConditionType, "Level", StringComparison.Ordinal))
            {
                continue;
            }

            if (!cond.Value.HasValue)
            {
                continue;
            }

            var v = (int)cond.Value.Value;
            if (v < 1 || v > MaxValidQuestLevel)
            {
                anomalies.Add(new MinLevelAnomalyDto(
                    QuestId: questId,
                    QuestName: questName,
                    ExtractedLevel: v));
                continue;
            }

            if (minLevel is null || v > minLevel.Value)
            {
                minLevel = v;
            }
        }

        return minLevel;
    }


    private string GetCurrentFilterSignature()
    {
        var side = GetSelectedProfileSideToken();
        var v = _questVisibility.Get();

        return $"side={side}|allEvents={(v.ShowAllEventQuests ? "1" : "0")}|xmas={(v.ShowChristmasEventQuests ? "1" : "0")}|hall={(v.ShowHalloweenEventQuests ? "1" : "0")}|mortar={(v.ShowMortarStrikesEventQuests ? "1" : "0")}|arena={(v.ShowArenaQuests ? "1" : "0")}";
    }

    private string GetSelectedProfileSideToken()
    {
        try
        {
            var profiles = _profileHelper.GetProfiles();
            if (profiles is null || profiles.Count == 0)
            {
                return "any";
            }

            var preferredId = _selection.TryGetSelectedProfileId();

            if (!string.IsNullOrWhiteSpace(preferredId))
            {
                var match = profiles.FirstOrDefault(p => string.Equals(p.Key!.ToString(), preferredId, StringComparison.OrdinalIgnoreCase));
                if (match.Value is not null)
                {
                    var pmc = match.Value!.CharacterData?.PmcData;
                    var info = pmc?.Info;
                    var side = info?.Side?.ToString() ?? string.Empty;
                    return NormalizeRequiredSide(side);
                }
            }

            // Deterministic selection: first profile id when sorted.
            var selected = profiles
                .OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase)
                .First();

            var selectedPmc = selected.Value!.CharacterData?.PmcData;
            var selectedInfo = selectedPmc?.Info;
            var selectedSide = selectedInfo?.Side?.ToString() ?? string.Empty;
            return NormalizeRequiredSide(selectedSide);
        }
        catch
        {
            // If profile data isn't available yet during early startup, do not filter by side.
            return "any";
        }
    }

    private static bool IsQuestVisibleForProfile(string requiredSide, string profileSide)
    {
        if (string.IsNullOrWhiteSpace(requiredSide) || string.Equals(requiredSide, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(profileSide) || string.Equals(profileSide, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(requiredSide, profileSide, StringComparison.OrdinalIgnoreCase);
    }

    private static bool QuestContainsArenaObjectives(
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        IReadOnlyList<QuestIndexObjectiveDto> failObjectives)
    {
        static bool HasArenaMapId(QuestIndexObjectiveLeafDto leaf)
        {
            if (leaf.Map is null)
            {
                return false;
            }

            if (string.Equals(leaf.Map.Id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (leaf.Map.Ids is null)
            {
                return false;
            }

            return leaf.Map.Ids.Any(id => string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase));
        }

        return objectives.Any(o => o.Leaves.Any(HasArenaMapId))
            || failObjectives.Any(o => o.Leaves.Any(HasArenaMapId));
    }

    private static string NormalizeRequiredSide(string side)
    {
        // The SPT quest model uses "Pmc" or "Scav".
        // Some datasets may use BEAR/USEC; we catalog them when present but do not infer.
        if (string.Equals(side, "Usec", StringComparison.Ordinal)) return "usec";
        if (string.Equals(side, "Bear", StringComparison.Ordinal)) return "bear";

        return "any";
    }

    private static int RequiredSideSortKey(string requiredSide)
    {
        if (string.Equals(requiredSide, "usec", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(requiredSide, "bear", StringComparison.OrdinalIgnoreCase)) return 2;
        return 0;
    }



    private MapRefDto NormalizeMapRef(MapRefDto map)
    {
        if (map.Id is null)
        {
            return map;
        }

        var rawId = map.Id.Trim();
        if (rawId.Length == 0)
        {
            return map;
        }

        // First: collapse known aliases (e.g. sandbox_high -> sandbox).
        var canonicalId = MapIdentityRegistry.TryResolveCanonicalId(rawId) ?? rawId;

        // Second: resolve MongoId -> canonical shortname when known.
        if (MapIdentityRegistry.TryResolveCanonicalIdFromMongoId(canonicalId, out var mongoCanonical) && !string.IsNullOrWhiteSpace(mongoCanonical))
        {
            canonicalId = mongoCanonical;
        }

        // Locale-backed display name (English-only for now, but sourced from global locale packs).
        var pretty = _mapLocale.GetDisplayName(canonicalId);

        return map with { Id = canonicalId, Name = pretty };
    }


}
