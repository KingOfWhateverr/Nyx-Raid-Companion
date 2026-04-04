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
public sealed partial class QuestIndexBuilder
{
    internal readonly ObjectiveMapAssigner _objectiveMapAssigner;
    internal readonly QuestZoneCatalogFileService _questZoneCatalogFile;
    internal readonly EventQuestCatalogFileService _eventQuestCatalogFile;
    internal readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    internal readonly SptDisplayNameResolver _displayNameResolver;
    internal readonly ProfileHelper _profileHelper;
    internal readonly SelectedProfileStore _selection;
    internal readonly QuestVisibilityStore _questVisibility;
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
        TraderQuestServiceUnlockIndex questServiceUnlockIndex,
        HideoutLocaleResolver hideoutLocale,
        HideoutQuestProductionUnlockIndex questProductionUnlockIndex,
        QuestIndexSourceReader questSourceReader,
        QuestIndexRewardExtractor rewardExtractor,
        ISptLogger<NyxsQuestTrackerMod> logger,
        SptDisplayNameResolver displayNameResolver)
    {
        _jsonUtil = jsonUtil;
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
        _questServiceUnlockIndex = questServiceUnlockIndex;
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
            var diagnostics = new QuestIndexDiagnosticsCollector();
            MapCatalog? mapCatalog = null;
            var mapCatalogDiagnostics = BuildNoMapCatalogDiagnostics();
            var mapResolutionCounters = new MapResolutionCounters();
            var definitionProjector = new QuestDefinitionProjector(this);
            var objectiveExtractor = new QuestObjectiveExtractor(this);
            var prerequisiteExtractor = new QuestPrerequisiteExtractor(this);
            var dtoAssembler = new QuestIndexDtoAssembler();

            // Ensure the shipped/runtime quest zone catalog exists and is loaded for this build.
            // This catalog is the single source of truth for zoneId -> mapId until a future client scraper updates it.
            _questZoneCatalogFile.LoadOrCreate();

            // Ensure the shipped/runtime event quest catalog exists and is loaded for this build.
            // Step 1 uses SPT's quest.json (eventQuests) only to seed the runtime file when missing.
            _eventQuestCatalogFile.LoadOrCreate();

            var questsFromDb = _questSourceReader.TryReadQuestsForIndexBuild();
            var questNameHintsById = questsFromDb
                .Where(q => q is not null)
                .ToDictionary(
                    q => q.Id.ToString(),
                    q => SelectQuestNameHint(q.Id.ToString(), q.Name, q.QuestName),
                    StringComparer.OrdinalIgnoreCase);

            var builtQuests = new List<QuestIndexQuestDto>(questsFromDb.Count);
            var profileSide = GetSelectedProfileSideToken();
            var visibility = _questVisibility.Get();
            var questConfig = _questConfig.GetOrLoad();

            var totalObjectiveRoots = 0;
            var totalObjectiveLeaves = 0;

            foreach (var quest in questsFromDb)
            {
                var definition = definitionProjector.Project(
                    quest,
                    profileSide,
                    visibility,
                    questConfig,
                    diagnostics,
                    context.MaxValidQuestLevel);

                if (definition is null)
                {
                    continue;
                }

                var extractedObjectives = objectiveExtractor.Extract(
                    definition,
                    questNameHintsById,
                    mapCatalog,
                    mapResolutionCounters,
                    diagnostics);

                if (!visibility.ShowArenaQuests && QuestContainsArenaObjectives(extractedObjectives.Objectives, extractedObjectives.FailObjectives))
                {
                    continue;
                }

                var prerequisites = prerequisiteExtractor.Extract(definition, diagnostics.UnknownConditionTypes);
                var rewards = AssembleRewards(definition);
                var questDto = dtoAssembler.AssembleQuest(
                    definition,
                    extractedObjectives,
                    prerequisites,
                    rewards,
                    _traderLocale.GetNickname(definition.TraderId));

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
                sw.ElapsedMilliseconds);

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

    internal IReadOnlyList<QuestLinkDto> ExtractQuestLinks(
        string questId,
        IReadOnlyList<object?> startConditions,
        IReadOnlyList<object?> failConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new QuestConditionTreeScanner(this)
            .ExtractQuestLinks(questId, startConditions, failConditions, unknownConditionTypes);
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
        MapCatalog? catalog,
        MapResolutionCounters counters)
    {
        return new QuestObjectiveMapFinalizer(this)
            .Finalize(questId, dbLocation, objectives, catalog, counters);
    }



    internal void ObserveQuestZones(string questId, QuestIndexObjectiveLeafDto leaf)
    {
        // Runtime quest-zone catalog mutation is intentionally disabled.
    }


    /// <summary>
    /// Serialize a quest condition (SPT runtime object) into a <see cref="JsonElement"/>.
    /// <para>
    /// IMPORTANT: Use SPT's <see cref="JsonUtil"/> rather than <see cref="System.Text.Json.JsonSerializer"/>
    /// so MongoId/ObjectId fields (e.g. <c>id</c>) serialize as their native string representations.
    /// </para>
    /// </summary>
    internal JsonElement SerializeToJsonElement(object value)
    {
        var json = _jsonUtil.Serialize(value) ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }


    internal string GetCurrentFilterSignature()
    {
        var side = GetSelectedProfileSideToken();
        var v = _questVisibility.Get();

        return $"side={side}|allEvents={(v.ShowAllEventQuests ? "1" : "0")}|xmas={(v.ShowChristmasEventQuests ? "1" : "0")}|hall={(v.ShowHalloweenEventQuests ? "1" : "0")}|mortar={(v.ShowMortarStrikesEventQuests ? "1" : "0")}|arena={(v.ShowArenaQuests ? "1" : "0")}";
    }

    internal string GetSelectedProfileSideToken()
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

    internal static bool IsQuestVisibleForProfile(string requiredSide, string profileSide)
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
        var derivedAssortRewards = _questAssortUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedServiceRewards = _questServiceUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedProductionRewards = _questProductionUnlockIndex.GetRewardsForQuest(definition.QuestId);
        rewards = _rewardExtractor.MergeRewards(rewards, derivedAssortRewards, derivedServiceRewards, derivedProductionRewards);

        var startingItems = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestStartedItemRewards(questJson)
            : Array.Empty<QuestRewardDto>();

        var failRewards = questJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractQuestFailRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();

        return new QuestRewardBuildModel(startingItems, rewards, failRewards);
    }

}
