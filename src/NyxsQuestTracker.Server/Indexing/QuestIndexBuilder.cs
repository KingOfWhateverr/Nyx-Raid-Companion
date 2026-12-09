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
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed partial class QuestIndexBuilder
{
    internal readonly ObjectiveMapAssigner _objectiveMapAssigner;
    internal readonly EventQuestCatalogFileService _eventQuestCatalogFile;
    internal readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    internal readonly SptDisplayNameResolver _displayNameResolver;
    internal readonly ProfileSelectionService _profileSelection;
    internal readonly QuestVisibilityStore _questVisibility;
    internal readonly SptSeasonalEventVisibilityResolver _seasonalVisibility;
    internal readonly SptQuestConfigProvider _questConfig;
    internal readonly MapLocaleResolver _mapLocale;
    internal readonly TraderLocaleResolver _traderLocale;
    internal readonly TraderQuestAssortUnlockIndex _questAssortUnlockIndex;
    internal readonly TraderQuestServiceUnlockIndex _questServiceUnlockIndex;
    internal readonly HideoutLocaleResolver _hideoutLocale;
    internal readonly HideoutQuestProductionUnlockIndex _questProductionUnlockIndex;
    internal readonly QuestIndexSourceReader _questSourceReader;
    internal readonly QuestIndexRewardExtractor _rewardExtractor;
    internal readonly JsonUtil _jsonUtil;

    public QuestIndexBuilder(
        JsonUtil jsonUtil,
        ProfileSelectionService profileSelection,
        QuestVisibilityStore questVisibility,
        SptSeasonalEventVisibilityResolver seasonalVisibility,
        SptQuestConfigProvider questConfig,
        ObjectiveMapAssigner objectiveMapAssigner,
        EventQuestCatalogFileService eventQuestCatalogFile,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderQuestAssortUnlockIndex questAssortUnlockIndex,
        TraderQuestServiceUnlockIndex questServiceUnlockIndex,
        HideoutLocaleResolver hideoutLocale,
        HideoutQuestProductionUnlockIndex questProductionUnlockIndex,
        QuestIndexSourceReader questSourceReader,
        QuestIndexRewardExtractor rewardExtractor,
        ISptLogger<NyxsQuestTrackerMod> logger,
        SptDisplayNameResolver displayNameResolver)
    {
        _jsonUtil = jsonUtil;
        _profileSelection = profileSelection;
        _questVisibility = questVisibility;
        _seasonalVisibility = seasonalVisibility;
        _questConfig = questConfig;
        _objectiveMapAssigner = objectiveMapAssigner;
        _eventQuestCatalogFile = eventQuestCatalogFile;
        _mapLocale = mapLocale;
        _traderLocale = traderLocale;
        _questAssortUnlockIndex = questAssortUnlockIndex;
        _questServiceUnlockIndex = questServiceUnlockIndex;
        _hideoutLocale = hideoutLocale;
        _questProductionUnlockIndex = questProductionUnlockIndex;
        _questSourceReader = questSourceReader;
        _rewardExtractor = rewardExtractor;
        _logger = logger;
        _displayNameResolver = displayNameResolver;
    }

    internal QuestIndexBuildResult Build(QuestIndexBuildContext context)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            _displayNameResolver.RefreshLocaleSnapshot();
            var activeLocaleCode = _displayNameResolver.ActiveLocaleCode;
            _questAssortUnlockIndex.Invalidate();
            _questServiceUnlockIndex.Invalidate();
            _questProductionUnlockIndex.Refresh();
            var diagnostics = new QuestIndexDiagnosticsCollector();
            var mapCatalogDiagnostics = QuestIndexDiagnosticsDefaults.BuildNoMapCatalogDiagnostics();
            var mapResolutionCounters = new MapResolutionCounters();
            var definitionProjector = new QuestDefinitionProjector(this);
            var objectiveExtractor = new QuestObjectiveExtractor(this);
            var prerequisiteExtractor = new QuestPrerequisiteExtractor(this);
            var dtoAssembler = new QuestIndexDtoAssembler();

            // Ensure the shipped/runtime event quest catalog exists and is loaded for this build.
            // SPT's eventQuests are offer gates; descendants are classified after all
            // prerequisite edges have been extracted below.
            _eventQuestCatalogFile.LoadOrCreate();
            var eventCatalog = _eventQuestCatalogFile.GetClassificationSnapshot();

            var questsFromDb = _questSourceReader.TryReadQuestsForIndexBuild();
            var questNameHintsById = questsFromDb
                .Where(q => q is not null)
                .ToDictionary(
                    q => q.Id.ToString(),
                    q => SelectQuestNameHint(q.Id.ToString(), q.Name, TryGetLegacyQuestName(q)),
                    StringComparer.OrdinalIgnoreCase);

            var builtQuests = new List<QuestIndexQuestDto>(questsFromDb.Count);
            var profileSide = GetSelectedProfileSideToken();
            var visibility = _seasonalVisibility.Resolve(_questVisibility.Get()).Effective;
            var questConfig = _questConfig.GetOrLoad();

            var totalObjectiveRoots = 0;
            var totalObjectiveLeaves = 0;

            // Do not apply profile or event visibility while projecting definitions. Event
            // membership is derived from the complete prerequisite graph, including quests
            // that will not be visible for the selected profile.
            var preparedDefinitions = new List<QuestPreparedDefinitionBuildModel>(questsFromDb.Count);
            foreach (var quest in questsFromDb)
            {
                var definition = definitionProjector.Project(
                    quest,
                    questConfig,
                    diagnostics,
                    context.MaxValidQuestLevel);
                var (eventPrerequisiteQuestIds, serializedStartConditions) = SerializeAndScanStartConditions(
                    definition.QuestId,
                    definition.StartConditions.Cast<object?>().ToArray(),
                    SerializeToJsonElement,
                    diagnostics.EventGraphWarnings);
                preparedDefinitions.Add(new QuestPreparedDefinitionBuildModel(
                    definition,
                    eventPrerequisiteQuestIds,
                    serializedStartConditions));
            }

            var eventClassification = EventQuestChainClassifier.Classify(
                BuildEventQuestGraphNodes(preparedDefinitions),
                eventCatalog);

            foreach (var prepared in preparedDefinitions)
            {
                var definition = prepared.Definition;
                eventClassification.MetadataByQuestId.TryGetValue(definition.QuestId, out var eventMetadata);

                if (!QuestIndexVisibilityFilter.ShouldInclude(
                        definition.RequiredSide,
                        profileSide,
                        eventMetadata,
                        visibility))
                {
                    continue;
                }

                var extractedObjectives = objectiveExtractor.Extract(
                    definition,
                    questNameHintsById,
                    mapResolutionCounters,
                    diagnostics);

                if (!visibility.Arena && QuestContainsArenaObjectives(extractedObjectives.Objectives, extractedObjectives.FailObjectives))
                {
                    continue;
                }

                // Visible quests retain the existing fail-fast parsing contract. The earlier
                // event graph pass is deliberately tolerant so malformed hidden/modded quests
                // cannot empty the complete player-facing index.
                var prerequisites = prerequisiteExtractor.Extract(
                    definition,
                    diagnostics.UnknownConditionTypes,
                    prepared.SerializedStartConditions);
                var rewards = AssembleRewards(definition);
                var questDto = dtoAssembler.AssembleQuest(
                    definition,
                    extractedObjectives,
                    prerequisites,
                    rewards,
                    _traderLocale.GetNickname(definition.TraderId),
                    eventMetadata);

                totalObjectiveRoots += extractedObjectives.RootCount;
                totalObjectiveLeaves += extractedObjectives.LeafCount;
                builtQuests.Add(questDto);
            }

            var finalizedQuests = dtoAssembler.FinalizeQuestOrdering(ApplyInferredMinLevels(builtQuests));
            sw.Stop();

            var dto = dtoAssembler.AssembleResponse(
                context.ApiVersion,
                finalizedQuests,
                totalObjectiveRoots,
                totalObjectiveLeaves,
                mapResolutionCounters,
                sw.ElapsedMilliseconds,
                activeLocaleCode);

            var success = questsFromDb.Count > 0 && diagnostics.BuildErrors.Count == 0;
            diagnostics.Log(_logger);

            return new QuestIndexBuildResult(
                dto,
                diagnostics.UnknownConditionTypes,
                success,
                dto.IndexVersion,
                new ConditionDiagnosticsResponseDto(
                    GeneratedAtUtc: dto.GeneratedAtUtc,
                    MapCatalog: mapCatalogDiagnostics,
                    ConditionTypes: diagnostics.ConditionDiagnostics.ToDtos(),
                    UnknownConditionTypes: diagnostics.UnknownConditionTypes,
                    MapResolutionStats: mapResolutionCounters.ToDto()),
                new MinLevelDiagnosticsResponseDto(
                    GeneratedAtUtc: dto.GeneratedAtUtc,
                    MaxValidLevel: context.MaxValidQuestLevel,
                    InvalidExtractedCount: diagnostics.MinLevelAnomalies.Count,
                    InvalidExtracted: (IReadOnlyList<Core.Models.MinLevelAnomalyDto>)diagnostics.MinLevelAnomalies
                        .OrderByDescending(x => x.ExtractedLevel)
                        .ThenBy(x => x.QuestId, StringComparer.OrdinalIgnoreCase)
                        .ToList()));
        }
        catch (Exception ex)
        {
            // Never throw from the index builder—callers must always get a response.
            _logger.Error($"[Nyx''s Quest Tracker] Fatal error building quest index (returning empty index): {ex}");

            var emptyStats = new QuestIndexStatsDto(QuestCount: 0, ObjectiveRootCount: 0, ObjectiveLeafCount: 0);
            var emptyHash = ComputeContentHash(context.ApiVersion, emptyStats, Array.Empty<QuestIndexQuestDto>(), _displayNameResolver.ActiveLocaleCode);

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
                MapCatalog: QuestIndexDiagnosticsDefaults.BuildNoMapCatalogDiagnostics(),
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

    internal IReadOnlyList<QuestLinkDto> ExtractQuestLinks(
        string questId,
        IReadOnlyList<object?> startConditions,
        IReadOnlyList<object?> failConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new QuestConditionTreeScanner(this)
            .ExtractQuestLinks(questId, startConditions, failConditions, unknownConditionTypes);
    }

    internal static IReadOnlyList<EventQuestGraphNode> BuildEventQuestGraphNodes(
        IEnumerable<QuestPreparedDefinitionBuildModel> preparedDefinitions)
    {
        return preparedDefinitions
            .Select(prepared => new EventQuestGraphNode(
                prepared.Definition.QuestId,
                prepared.EventPrerequisiteQuestIds
                    .Where(questId => !string.IsNullOrWhiteSpace(questId))
                    .Select(questId => questId.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(questId => questId, StringComparer.OrdinalIgnoreCase)
                    .ToArray()))
            .ToArray();
    }

    internal static IReadOnlyList<string> ExtractEventPrerequisiteQuestIds(
        string questId,
        IReadOnlyList<object?> startConditions,
        Func<object, JsonElement> serialize,
        ICollection<string> warnings)
    {
        return SerializeAndScanStartConditions(questId, startConditions, serialize, warnings).EventPrerequisiteQuestIds;
    }

    internal static (IReadOnlyList<string> EventPrerequisiteQuestIds, IReadOnlyList<JsonElement>? SerializedStartConditions) SerializeAndScanStartConditions(
        string questId,
        IReadOnlyList<object?> startConditions,
        Func<object, JsonElement> serialize,
        ICollection<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(startConditions);
        ArgumentNullException.ThrowIfNull(serialize);
        ArgumentNullException.ThrowIfNull(warnings);

        var prerequisiteQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var serializedRoots = new List<JsonElement>(startConditions.Count);
        var allSerialized = true;

        for (var conditionIndex = 0; conditionIndex < startConditions.Count; conditionIndex++)
        {
            var condition = startConditions[conditionIndex];
            if (condition is null)
            {
                warnings.Add($"quest={questId}, start[{conditionIndex}]: null condition");
                allSerialized = false;
                continue;
            }

            try
            {
                var root = serialize(condition);
                serializedRoots.Add(root);
                ScanForQuestLinks(
                    root,
                    QuestLinkKinds.Prerequisite,
                    (_, targetQuestId, _) => prerequisiteQuestIds.Add(targetQuestId.Trim()));
            }
            catch (Exception ex)
            {
                warnings.Add($"quest={questId}, start[{conditionIndex}]: {ex.Message}");
                allSerialized = false;
            }
        }

        var sortedPrereqs = prerequisiteQuestIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return (sortedPrereqs, allSerialized ? serializedRoots.ToArray() : null);
    }

    internal IReadOnlyList<QuestStartRequirementDto> ExtractStartRequirements(
        string questId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new QuestConditionTreeScanner(this)
            .ExtractStartRequirements(questId, startConditions, unknownConditionTypes);
    }

    internal IEnumerable<JsonElement> SafeSerializeConditionRoots(
        IReadOnlyList<object?> conditions,
        Dictionary<string, int> unknownConditionTypes,
        string questId,
        string category)
    {
        return new QuestConditionTreeScanner(this)
            .SafeSerializeConditionRoots(conditions, unknownConditionTypes, questId, category);
    }

    internal static void ScanForQuestLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
    {
        QuestConditionTreeScanner.ScanForQuestLinks(element, kind, emit);
    }

    internal static void ScanForStartRequirements(JsonElement element, Action<QuestStartRequirementDto> emit)
    {
        QuestConditionTreeScanner.ScanForStartRequirements(element, emit);
    }

    internal (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
        string questId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new QuestConditionTreeScanner(this)
            .ExtractAcceptDelaySecondsRange(questId, startConditions, unknownConditionTypes);
    }

    internal static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
    {
        QuestConditionTreeScanner.ScanForAcceptDelayRanges(element, emit);
    }

    internal IReadOnlyList<QuestIndexObjectiveDto> FinalizeObjectives(
        string questId,
        string? dbLocation,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        MapResolutionCounters counters)
    {
        return new QuestObjectiveMapFinalizer(this)
            .Finalize(questId, dbLocation, objectives, counters);
    }


    // SPT's JsonUtil preserves MongoId/ObjectId fields that System.Text.Json would flatten incorrectly.
    internal JsonElement SerializeToJsonElement(object value)
    {
        var json = _jsonUtil.Serialize(value) ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }


    internal string GetCurrentFilterSignature()
    {
        var side = GetSelectedProfileSideToken();
        var activeLocale = _displayNameResolver.ActiveLocaleCode;
        var effective = _seasonalVisibility.Resolve(_questVisibility.Get()).Effective;
        var eventCatalogRevision = _eventQuestCatalogFile.GetClassificationSnapshot().Revision;

        return $"side={side}|locale={activeLocale}|eventCatalog={eventCatalogRevision}|other={(effective.OtherEvents ? "1" : "0")}|xmas={(effective.Christmas ? "1" : "0")}|hall={(effective.Halloween ? "1" : "0")}|mortar={(effective.MortarStrikes ? "1" : "0")}|arena={(effective.Arena ? "1" : "0")}";
    }

    internal string GetSelectedProfileSideToken()
    {
        try
        {
            var selected = _profileSelection.ResolveSelected();
            if (string.IsNullOrWhiteSpace(selected.ProfileId))
            {
                return "any";
            }

            var selectedInfo = ProfileValueReader.GetObject(selected.PmcData, "Info");
            var selectedSide = ProfileValueReader.GetString(selectedInfo, "Side") ?? string.Empty;
            return NormalizeRequiredSide(selectedSide);
        }
        catch
        {
            // If profile data isn't available yet during early startup, do not filter by side.
            return "any";
        }
    }

    internal static bool QuestContainsArenaObjectives(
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

    private string? SelectQuestNameHint(string questId, string? localeKeyOrName, string? questName)
    {
        if (!string.IsNullOrWhiteSpace(localeKeyOrName))
        {
            var candidate = localeKeyOrName.Trim();
            if (_displayNameResolver.TryGetGlobalLocaleValue(candidate, out var resolved)
                && !string.IsNullOrWhiteSpace(resolved))
            {
                return candidate;
            }

            if (!LooksLikeQuestLocaleKey(candidate))
            {
                return candidate;
            }
        }

        if (!string.IsNullOrWhiteSpace(questName))
        {
            return questName.Trim();
        }

        return string.IsNullOrWhiteSpace(localeKeyOrName) ? questId : localeKeyOrName.Trim();
    }

    internal static string? TryGetLegacyQuestName(SptQuest quest)
    {
        if (quest.ExtensionData is not null
            && quest.ExtensionData.TryGetValue("QuestName", out var raw))
        {
            switch (raw)
            {
                case string text when !string.IsNullOrWhiteSpace(text):
                    return text;
                case JsonElement el when el.ValueKind == JsonValueKind.String:
                    var elText = el.GetString();
                    if (!string.IsNullOrWhiteSpace(elText))
                    {
                        return elText;
                    }

                    break;
            }
        }

        return null;
    }

    private static bool LooksLikeQuestLocaleKey(string value)
    {
        var parts = value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        var id = parts[0].Replace("-", string.Empty, StringComparison.Ordinal);
        if (id.Length < 20 || !id.All(Uri.IsHexDigit))
        {
            return false;
        }

        var suffix = parts[1];
        return suffix.Equals("name", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("title", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("description", StringComparison.OrdinalIgnoreCase)
               || suffix.EndsWith("MessageText", StringComparison.OrdinalIgnoreCase);
    }


    internal static string NormalizeRequiredSide(string side)
    {
        // The SPT quest model uses "Pmc" or "Scav".
        // Some datasets may use BEAR/USEC; we catalog them when present but do not infer.
        if (string.Equals(side, "Usec", StringComparison.Ordinal)) return "usec";
        if (string.Equals(side, "Bear", StringComparison.Ordinal)) return "bear";

        return "any";
    }

    internal static int RequiredSideSortKey(string requiredSide)
    {
        if (string.Equals(requiredSide, "usec", StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(requiredSide, "bear", StringComparison.OrdinalIgnoreCase)) return 2;
        return 0;
    }


    internal MapRefDto NormalizeMapRef(MapRefDto map)
        => NormalizeMapRef(map, _mapLocale);

    internal static MapRefDto NormalizeMapRef(MapRefDto map, MapLocaleResolver? mapLocale)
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
        var pretty = mapLocale?.GetDisplayName(canonicalId) ?? map.Name;

        return map with { Id = canonicalId, Name = pretty };
    }

    private QuestRewardBuildModel AssembleRewards(QuestDefinitionBuildModel definition)
    {
        JsonElement questJson;
        try
        {
            questJson = _rewardExtractor.SerializeQuest(definition.Quest, SerializeToJsonElement);
        }
        catch
        {
            questJson = default;
        }

        var rewards = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestSuccessRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();
        var startedUnlockRewards = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestStartedUnlockRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();
        var derivedAssortRewards = _questAssortUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedServiceRewards = _questServiceUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedProductionRewards = _questProductionUnlockIndex.GetRewardsForQuest(definition.QuestId);
        rewards = _rewardExtractor.MergeRewards(
            rewards,
            startedUnlockRewards,
            derivedAssortRewards,
            derivedServiceRewards,
            derivedProductionRewards);

        var startingItems = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestStartedItemRewards(questJson)
            : Array.Empty<QuestRewardDto>();

        var failRewards = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestFailRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();

        return new QuestRewardBuildModel(startingItems, rewards, failRewards);
    }

}
