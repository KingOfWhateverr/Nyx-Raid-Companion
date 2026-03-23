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
            var diagnostics = new QuestIndexDiagnosticsCollector();
            MapCatalog? mapCatalog = null;
            var mapCatalogDiagnostics = BuildNoMapCatalogDiagnostics();
            var mapResolutionCounters = new MapResolutionCounters();
            var definitionProjector = new QuestDefinitionProjector(this);
            var objectiveExtractor = new QuestObjectiveExtractor(this);
            var prerequisiteExtractor = new QuestPrerequisiteExtractor(this);
            var rewardAssemblyService = new QuestRewardAssemblyService(this);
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
                .ToDictionary(q => q.Id.ToString(), q => q.Name ?? q.QuestName, StringComparer.OrdinalIgnoreCase);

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
                var rewards = rewardAssemblyService.Assemble(definition);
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
                    InvalidExtracted: diagnostics.MinLevelAnomalies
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
        return new QuestConditionTreeScanner(this)
            .ExtractQuestLinks(questId, startConditions, failConditions, unknownConditionTypes);
    }

    private IEnumerable<JsonElement> SafeSerializeConditionRoots(
        IReadOnlyList<object?> conditions,
        Dictionary<string, int> unknownConditionTypes,
        string questId,
        string category)
    {
        return new QuestConditionTreeScanner(this)
            .SafeSerializeConditionRoots(conditions, unknownConditionTypes, questId, category);
    }

    private static void ScanForQuestLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
    {
        QuestConditionTreeScanner.ScanForQuestLinks(element, kind, emit);
    }

    private (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
        string questId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new QuestConditionTreeScanner(this)
            .ExtractAcceptDelaySecondsRange(questId, startConditions, unknownConditionTypes);
    }

    private static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
    {
        QuestConditionTreeScanner.ScanForAcceptDelayRanges(element, emit);
    }

    private IReadOnlyList<QuestIndexObjectiveDto> FinalizeObjectives(
        string questId,
        string? dbLocation,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        MapCatalog? catalog,
        MapResolutionCounters counters)
    {
        return new QuestObjectiveMapFinalizer(this)
            .Finalize(questId, dbLocation, objectives, catalog, counters);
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
