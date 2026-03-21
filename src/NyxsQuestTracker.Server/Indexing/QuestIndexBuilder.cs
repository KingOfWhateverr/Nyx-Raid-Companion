using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

[Injectable]
public sealed class QuestIndexBuilder
{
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
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly HideoutQuestProductionUnlockIndex _questProductionUnlockIndex;
    private readonly QuestIndexSourceReader _questSourceReader;
    private readonly QuestIndexRewardExtractor _rewardExtractor;
    private readonly JsonUtil _jsonUtil;

    public QuestIndexBuilder(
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
        HideoutLocaleResolver hideoutLocale,
        HideoutQuestProductionUnlockIndex questProductionUnlockIndex,
        QuestIndexSourceReader questSourceReader,
        QuestIndexRewardExtractor rewardExtractor,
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
        _hideoutLocale = hideoutLocale;
        _questProductionUnlockIndex = questProductionUnlockIndex;
        _questSourceReader = questSourceReader;
        _rewardExtractor = rewardExtractor;
        _logger = logger;
        _displayNameResolver = displayNameResolver;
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


    internal QuestIndexBuildResult Build(QuestIndexBuildContext context)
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

            var questsFromDb = _questSourceReader.TryReadQuestsForIndexBuild();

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

                var minLevel = ExtractMinLevel(questId, displayQuestName, startConditions, minLevelAnomalies, context.MaxValidQuestLevel);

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
                objectives = PopulateObjectiveTexts(questId, objectives, questNameHintsById, isFailObjectiveSet: false);
                failObjectives = PopulateObjectiveTexts(questId, failObjectives, questNameHintsById, isFailObjectiveSet: true);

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

                JsonElement questJson;
                try
                {
                    questJson = _rewardExtractor.SerializeQuest(quest, SerializeToJsonElement);
                }
                catch
                {
                    questJson = default;
                }

                // Best-effort quest rewards (UI display only).
                var rewards = questJson.ValueKind == JsonValueKind.Object
                    ? _rewardExtractor.ExtractQuestSuccessRewards(questJson, traderId)
                    : Array.Empty<QuestRewardDto>();
                var derivedAssortRewards = _questAssortUnlockIndex.GetRewardsForQuest(questId);
                var derivedProductionRewards = _questProductionUnlockIndex.GetRewardsForQuest(questId);
                rewards = _rewardExtractor.MergeRewards(rewards, derivedAssortRewards, derivedProductionRewards);

                // Best-effort starting item grants (UI display only).
                var startingItems = questJson.ValueKind == JsonValueKind.Object
                    ? _rewardExtractor.ExtractQuestStartedItemRewards(questJson)
                    : Array.Empty<QuestRewardDto>();

                // Best-effort fail rewards (UI display only).
                var failRewards = questJson.ValueKind == JsonValueKind.Object
                    ? _rewardExtractor.ExtractQuestFailRewards(questJson, traderId)
                    : Array.Empty<QuestRewardDto>();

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
                    StartingItems: startingItems,
                    Rewards: rewards,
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

            var contentHash = ComputeContentHash(context.ApiVersion, stats, quests);
            var indexVersion = contentHash;

            sw.Stop();

            var dto = new QuestIndexResponseDto(
                ApiVersion: context.ApiVersion,
                IndexVersion: indexVersion,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: sw.ElapsedMilliseconds,
                Stats: stats,
                Quests: quests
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

            return new QuestIndexBuildResult(dto, unknownConditionTypes, success, contentHash,
                new ConditionDiagnosticsResponseDto(
                    GeneratedAtUtc: dto.GeneratedAtUtc,
                    MapCatalog: mapCatalogDiagnostics,
                    ConditionTypes: conditionDiagnostics.ToDtos(),
                    UnknownConditionTypes: unknownConditionTypes,
                    MapResolutionStats: mapResolutionCounters.ToDto()),
                new MinLevelDiagnosticsResponseDto(
                    GeneratedAtUtc: dto.GeneratedAtUtc,
                    MaxValidLevel: context.MaxValidQuestLevel,
                    InvalidExtractedCount: minLevelAnomalies.Count,
                    InvalidExtracted: minLevelAnomalies
                        .OrderByDescending(x => x.ExtractedLevel)
                        .ThenBy(x => x.QuestId, StringComparer.OrdinalIgnoreCase)
                        .ToList()));
        }
        catch (Exception ex)
        {
            // Never throw from the index builder—callers must always get a response.
            _logger.Error($"[Nyx''s Quest Tracker] Fatal error building quest index (returning empty index): {ex}");

            var emptyStats = new QuestIndexStatsDto(QuestCount: 0, ObjectiveRootCount: 0, ObjectiveLeafCount: 0);
            var emptyHash = ComputeContentHash(context.ApiVersion, emptyStats, Array.Empty<QuestIndexQuestDto>());

            var dto = new QuestIndexResponseDto(
                ApiVersion: context.ApiVersion,
                IndexVersion: emptyHash,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: 0,
                Stats: emptyStats,
                Quests: []
            );

            var conditionDiagnostics = new ConditionDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MapCatalog: BuildNoMapCatalogDiagnostics(),
                ConditionTypes: [],
                UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], [])
            );

            var minLevelDiagnostics = new MinLevelDiagnosticsResponseDto(
                GeneratedAtUtc: dto.GeneratedAtUtc,
                MaxValidLevel: context.MaxValidQuestLevel,
                InvalidExtractedCount: 0,
                InvalidExtracted: []
            );

            return new QuestIndexBuildResult(dto, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), false, dto.IndexVersion, conditionDiagnostics, minLevelDiagnostics);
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
                .Where(id => !string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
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



    private void ObserveQuestZones(string questId, QuestIndexObjectiveLeafDto leaf)
    {
        // Runtime quest-zone catalog mutation is intentionally disabled.
    }


    private IReadOnlyList<QuestIndexObjectiveDto> PopulateObjectiveTexts(
        string questId,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        IReadOnlyDictionary<string, string?> questNameHintsById,
        bool isFailObjectiveSet)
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

                if (isFailObjectiveSet)
                {
                    var synthesizedFailText = TryBuildFailObjectiveText(leaf, text);
                    if (!string.IsNullOrWhiteSpace(synthesizedFailText))
                    {
                        text = synthesizedFailText;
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

    private static string? TryBuildFailObjectiveText(QuestIndexObjectiveLeafDto leaf, string? currentText)
    {
        if (string.Equals(leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
        {
            return BuildQuestFailObjectiveText(leaf, currentText);
        }

        if (!ShouldReplaceFailObjectiveText(currentText, leaf.ConditionType))
        {
            return null;
        }

        if (string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase))
        {
            return BuildKillFailObjectiveText(leaf);
        }

        return null;
    }

    private static bool ShouldReplaceFailObjectiveText(string? currentText, string? conditionType)
    {
        if (string.IsNullOrWhiteSpace(currentText))
        {
            return true;
        }

        if (currentText.StartsWith("Counter:", StringComparison.OrdinalIgnoreCase)
            || currentText.StartsWith("Kills Counter:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(conditionType, "Kills", StringComparison.OrdinalIgnoreCase)
            && currentText.EndsWith("Counter", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string? BuildQuestFailObjectiveText(QuestIndexObjectiveLeafDto leaf, string? currentText)
    {
        if (!string.IsNullOrWhiteSpace(currentText))
        {
            var trimmed = currentText.Trim();

            if (trimmed.StartsWith("Do not complete the quest ", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            if (!string.Equals(trimmed, "Quest", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Quest ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("You must not ", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("Do not ", StringComparison.OrdinalIgnoreCase))
            {
                return $"Do not complete the quest {trimmed}";
            }
        }

        if (!string.IsNullOrWhiteSpace(leaf.Target))
        {
            return $"Do not complete the quest {leaf.Target.Trim()}";
        }

        return "Do not complete the linked quest";
    }


    private static string? BuildKillFailObjectiveText(QuestIndexObjectiveLeafDto leaf)
    {
        var botRoles = leaf.BotRoles
            ?.Where(static role => !string.IsNullOrWhiteSpace(role))
            .Select(static role => role.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (botRoles is null || botRoles.Count == 0)
        {
            return "Do not kill the target";
        }

        if (botRoles.Count == 1)
        {
            return $"Do not kill {FormatBotRoleLabel(botRoles[0])}";
        }

        if (botRoles.All(IsBossLikeBotRole))
        {
            return "Do not kill any boss";
        }

        if (botRoles.Count <= 3)
        {
            return $"Do not kill {FormatHumanList(botRoles.Select(FormatBotRoleLabel))}";
        }

        return "Do not kill any tracked target";
    }

    private static bool IsBossLikeBotRole(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return false;
        }

        return role.StartsWith("boss", StringComparison.OrdinalIgnoreCase)
            || role.StartsWith("follower", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatBotRoleLabel(string role)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return "the target";
        }

        return role.Trim() switch
        {
            "bossSanitar" => "Sanitar",
            "bossKilla" => "Killa",
            "bossGluhar" => "Glukhar",
            "bossTagilla" => "Tagilla",
            "bossBully" => "Reshala",
            "bossBoar" => "Kaban",
            "bossKojaniy" => "Shturman",
            "bossKnight" => "Knight",
            "followerBigPipe" => "Big Pipe",
            "followerBirdEye" => "Birdeye",
            "bossKolontay" => "Kollontay",
            "bossZryachiy" => "Zryachiy",
            "bossPartisan" => "Partisan",
            _ => SplitCamelCaseToken(role.Trim()),
        };
    }

    private static string SplitCamelCaseToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(value[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string FormatHumanList(IEnumerable<string> values)
    {
        var items = values
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();

        return items.Count switch
        {
            0 => string.Empty,
            1 => items[0],
            2 => $"{items[0]} or {items[1]}",
            _ => string.Join(", ", items.Take(items.Count - 1)) + ", or " + items[^1],
        };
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


    private static int? ExtractMinLevel(string questId, string questName, IReadOnlyList<SptQuestCondition> startConditions, List<MinLevelAnomalyDto> anomalies, int maxValidQuestLevel)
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
            if (v < 1 || v > maxValidQuestLevel)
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
