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
using NyxsQuestTracker.Server.Hideout;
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

    // Escape from Tarkov currently caps PMC level at 79. Any extracted quest level above this is treated as invalid.
    private const int MaxValidQuestLevel = 79;

    private readonly QuestHelper _questHelper;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;
    private readonly QuestVisibilityStore _questVisibility;
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly QuestIndexSourceReader _questSourceReader;
    private readonly QuestIndexTreeBuilder _treeBuilder;
    private readonly QuestIndexBuilder _questIndexBuilder;

    // Quest-zone (TriggerWithId) disambiguation requires client-supplied data; no server-side overrides yet.
    private readonly JsonUtil _jsonUtil;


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
        var (state, startedTicks, completedTicks, lastError) = _runtimeState.GetBuildStateSnapshot();

        var started = startedTicks == 0 ? null : new DateTime(startedTicks, DateTimeKind.Utc).ToString("O");
        var completed = completedTicks == 0 ? null : new DateTime(completedTicks, DateTimeKind.Utc).ToString("O");

        return new IndexBuildStateSnapshot(state.ToString(), started, completed, lastError);
    }

    /// <summary>True when an index build is currently in progress.</summary>
    public bool IsIndexBuildInProgress =>
        _runtimeState.IsBuildInProgress;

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
        if (!_runtimeState.TryBeginBuild(blockIfReady: false))
        {
            return false;
        }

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
        QuestIndexRuntimeState runtimeState,
        QuestIndexSourceReader questSourceReader,
        QuestIndexTreeBuilder treeBuilder,
        QuestIndexBuilder questIndexBuilder,
        ISptLogger<NyxsQuestTrackerMod> logger,
        SptDisplayNameResolver displayNameResolver)
    {
        _jsonUtil = jsonUtil;
        _questHelper = questHelper;
        _profileHelper = profileHelper;
        _selection = selection;
        _questVisibility = questVisibility;
        _runtimeState = runtimeState;
        _questSourceReader = questSourceReader;
        _treeBuilder = treeBuilder;
        _questIndexBuilder = questIndexBuilder;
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
        if (!_runtimeState.TryBeginBuild(blockIfReady: true))
        {
            return;
        }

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
                _runtimeState.MarkNotStarted();
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(index, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = false
            });

            var hash = QuestIndexDiskCache.ComputeSha256Hex(bytes);
            var wrote = QuestIndexDiskCache.WriteIfChanged(bytes, hash);
            _logger.Debug($"[Nyx''s Quest Tracker] Rebuild persisted index to disk (changed={wrote}, sha256={hash}).");

            _runtimeState.UpdatePersistedIndexContentHash(hash);

            _runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Quest index rebuild failed: {ex}");

            _runtimeState.MarkFailed(ex.ToString());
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
        _runtimeState.MarkBuildStarted();

        if (!_runtimeState.TryMarkStartupWarmCompleted())
        {
            // Another lifecycle/capture point already completed the warm.
            _runtimeState.MarkReady();
            return;
        }

        try
        {
            // Emit a single warning when a disk-backed snapshot is not present,
            // which implies a full rebuild is required for this run.
            var (indexPath, hashPath) = QuestIndexDiskCache.GetPaths();
            if (_runtimeState.ShouldLogStartupRebuildWarning())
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
                if (_runtimeState.ShouldLogDbNotReady())
                {
                    _logger.Info("[Nyx''s Quest Tracker] Startup warm skipped: DB not ready yet. Will retry when invoked later (e.g., PostDBModLoader).");
                }

                _runtimeState.MarkNotStarted();
                _runtimeState.ResetStartupWarmCompleted();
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

            _runtimeState.UpdatePersistedIndexContentHash(hash);

            _runtimeState.MarkReady();
        }
        catch (Exception ex)
        {
            // Never break server startup; this is best-effort. Allow retry on next call.
            _logger.Error($"[Nyx''s Quest Tracker] Startup index warm/persist failed: {ex}");

            _runtimeState.MarkFailed(ex.ToString());

            _runtimeState.ResetStartupWarmCompleted();
        }
    }

    /// <summary>
    /// Get the cached v2 tree index, or build it on-demand.
    /// </summary>
    public QuestTreeIndexResponseDto GetOrBuildTree(bool forceRebuild = false)
    {
        // Ensure v1 index exists (also ensures diagnostics caches are populated).
        var index = GetOrBuild(forceRebuild);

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
            var tree = _treeBuilder.BuildTreeFromIndex(index, sw.ElapsedMilliseconds);
            _runtimeState.StoreTree(tree, index.IndexVersion);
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
        return _questSourceReader.GetRawQuestsFromDb();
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
        if (!forceRebuild && _runtimeState.TryGetCachedIndex(filterSignature, out var cachedIndex))
        {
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
                return cachedIndex;
            }

            if (forceRebuild)
            {
                _logger.Warning("[Nyx''s Quest Tracker] Quest index rebuild requested (forceRebuild=true).");
            }

            var cachePresentBeforeBuild = _runtimeState.HasCachedIndex;
            var rebuildReason = forceRebuild ? "Forced" : (cachePresentBeforeBuild ? "CacheBypass" : "CacheMissing");

            var buildResult = _questIndexBuilder.Build(new QuestIndexBuildContext(CurrentApiVersion, MaxValidQuestLevel));
            var dto = buildResult.Dto;
            var unknownConditionTypes = buildResult.UnknownConditionTypes;
            var success = buildResult.Success;
            var contentHash = buildResult.ContentHash;

            // If a rebuild produced identical content, keep the previous cached instance
            // (stable GeneratedAtUtc + stable IndexVersion) to make UI diffing reliable.
            if (_runtimeState.TryGetCachedIndexByContentHash(contentHash, out cachedIndex))
            {
                dto = cachedIndex;
            }

            if (success)
            {
                _runtimeState.StoreSuccessfulBuild(dto, contentHash, filterSignature, buildResult.ConditionDiagnostics, buildResult.MinLevelDiagnostics);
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

        return _runtimeState.GetConditionDiagnosticsOrDefault(BuildNoMapCatalogDiagnostics());
    }

    /// <summary>
    /// Get cached quest min-level diagnostics for the last index build.
    /// </summary>
    public MinLevelDiagnosticsResponseDto GetOrBuildMinLevelDiagnostics(bool forceRebuild = false)
    {
        // Ensure the index and diagnostics are built together.
        GetOrBuild(forceRebuild);

        return _runtimeState.GetMinLevelDiagnosticsOrDefault(MaxValidQuestLevel);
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

    private static string NormalizeRequiredSide(string side)
    {
        // The SPT quest model uses "Pmc" or "Scav".
        // Some datasets may use BEAR/USEC; we catalog them when present but do not infer.
        if (string.Equals(side, "Usec", StringComparison.Ordinal)) return "usec";
        if (string.Equals(side, "Bear", StringComparison.Ordinal)) return "bear";

        return "any";
    }


}
