using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed partial class TaskIndexBuilder
{
    internal readonly ObjectiveMapAssigner _objectiveMapAssigner;
    internal readonly EventTaskCatalogFileService _eventTaskCatalogFile;
    internal readonly ISptLogger<NyxRaidCompanionMod> _logger;
    internal readonly SptDisplayNameResolver _displayNameResolver;
    internal readonly ProfileSelectionService _profileSelection;
    internal readonly TaskVisibilityStore _taskVisibility;
    internal readonly SptSeasonalEventVisibilityResolver _seasonalVisibility;
    internal readonly SptTaskConfigProvider _taskConfig;
    internal readonly MapLocaleResolver _mapLocale;
    internal readonly TraderLocaleResolver _traderLocale;
    internal readonly TraderTaskAssortUnlockIndex _taskAssortUnlockIndex;
    internal readonly TraderTaskServiceUnlockIndex _taskServiceUnlockIndex;
    internal readonly HideoutLocaleResolver _hideoutLocale;
    internal readonly HideoutTaskProductionUnlockIndex _taskProductionUnlockIndex;
    internal readonly SptQuestSourceReader _taskSourceReader;
    internal readonly TaskIndexRewardExtractor _rewardExtractor;
    internal readonly JsonUtil _jsonUtil;

    public TaskIndexBuilder(
        JsonUtil jsonUtil,
        ProfileSelectionService profileSelection,
        TaskVisibilityStore taskVisibility,
        SptSeasonalEventVisibilityResolver seasonalVisibility,
        SptTaskConfigProvider taskConfig,
        ObjectiveMapAssigner objectiveMapAssigner,
        EventTaskCatalogFileService eventTaskCatalogFile,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderTaskAssortUnlockIndex taskAssortUnlockIndex,
        TraderTaskServiceUnlockIndex taskServiceUnlockIndex,
        HideoutLocaleResolver hideoutLocale,
        HideoutTaskProductionUnlockIndex taskProductionUnlockIndex,
        SptQuestSourceReader taskSourceReader,
        TaskIndexRewardExtractor rewardExtractor,
        ISptLogger<NyxRaidCompanionMod> logger,
        SptDisplayNameResolver displayNameResolver)
    {
        _jsonUtil = jsonUtil;
        _profileSelection = profileSelection;
        _taskVisibility = taskVisibility;
        _seasonalVisibility = seasonalVisibility;
        _taskConfig = taskConfig;
        _objectiveMapAssigner = objectiveMapAssigner;
        _eventTaskCatalogFile = eventTaskCatalogFile;
        _mapLocale = mapLocale;
        _traderLocale = traderLocale;
        _taskAssortUnlockIndex = taskAssortUnlockIndex;
        _taskServiceUnlockIndex = taskServiceUnlockIndex;
        _hideoutLocale = hideoutLocale;
        _taskProductionUnlockIndex = taskProductionUnlockIndex;
        _taskSourceReader = taskSourceReader;
        _rewardExtractor = rewardExtractor;
        _logger = logger;
        _displayNameResolver = displayNameResolver;
    }

    internal TaskIndexBuildResult Build(TaskIndexBuildContext context, string? selectedSide = null)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            _displayNameResolver.RefreshLocaleSnapshot();
            var activeLocaleCode = _displayNameResolver.ActiveLocaleCode;
            _taskAssortUnlockIndex.Invalidate();
            _taskServiceUnlockIndex.Invalidate();
            _taskProductionUnlockIndex.Refresh();
            var diagnostics = new BuildDiagnostics();
            var mapResolutionCounters = new MapResolutionCounters();
            var definitionProjector = new TaskDefinitionProjector(this);
            var objectiveExtractor = new TaskObjectiveExtractor(this);
            var prerequisiteExtractor = new TaskPrerequisiteExtractor(this);
            var dtoAssembler = new TaskIndexDtoAssembler();

            // Ensure the shipped/runtime event task catalog exists and is loaded for this build.
            // SPT's eventTasks are offer gates; descendants are classified after all
            // prerequisite edges have been extracted below.
            _eventTaskCatalogFile.LoadOrCreate();
            var eventCatalog = _eventTaskCatalogFile.GetClassificationSnapshot();

            var tasksFromDb = _taskSourceReader.TryReadTasksForIndexBuild();
            var taskNameHintsById = tasksFromDb
                .Where(q => q is not null)
                .ToDictionary(
                    q => q.Id.ToString(),
                    q => SelectTaskNameHint(q.Id.ToString(), q.Name, q.QuestName),
                    StringComparer.OrdinalIgnoreCase);

            var builtTasks = new List<TaskIndexTaskDto>(tasksFromDb.Count);
            var profileFilter = (selectedSide ?? GetSelectedProfileSideToken()).Split('|', 2);
            var profileSide = NormalizeRequiredSide(profileFilter[0]);
            var profileEdition = profileFilter.Length > 1 ? profileFilter[1] : null;
            var visibility = _seasonalVisibility.Resolve(_taskVisibility.Get()).Effective;
            var taskConfig = _taskConfig.GetOrLoad();

            var totalObjectiveRoots = 0;
            var totalObjectiveLeaves = 0;

            // Do not apply profile or event visibility while projecting definitions. Event
            // membership is derived from the complete prerequisite graph, including tasks
            // that will not be visible for the selected profile.
            var preparedDefinitions = new List<TaskPreparedDefinitionBuildModel>(tasksFromDb.Count);
            foreach (var task in tasksFromDb)
            {
                var definition = definitionProjector.Project(
                    task,
                    taskConfig,
                    context.MaxValidTaskLevel);
                var (eventPrerequisiteTaskIds, serializedStartConditions) = SerializeAndScanStartConditions(
                    definition.TaskId,
                    definition.StartConditions.Cast<object?>().ToArray(),
                    SerializeToJsonElement,
                    diagnostics.EventGraphWarnings);
                preparedDefinitions.Add(new TaskPreparedDefinitionBuildModel(
                    definition,
                    eventPrerequisiteTaskIds,
                    serializedStartConditions));
            }

            var eventClassification = EventTaskChainClassifier.Classify(
                BuildEventTaskGraphNodes(preparedDefinitions),
                eventCatalog);

            foreach (var prepared in preparedDefinitions)
            {
                var definition = prepared.Definition;
                eventClassification.MetadataByTaskId.TryGetValue(definition.TaskId, out var eventMetadata);

                if (!taskConfig.AllowsEdition(definition.TaskId, profileEdition)
                    || !TaskIndexVisibilityFilter.ShouldInclude(
                        definition.RequiredSide,
                        profileSide,
                        eventMetadata,
                        visibility))
                {
                    continue;
                }

                var extractedObjectives = objectiveExtractor.Extract(
                    definition,
                    taskNameHintsById,
                    mapResolutionCounters,
                    diagnostics);

                if (!visibility.Arena && TaskContainsArenaObjectives(extractedObjectives.Objectives, extractedObjectives.FailObjectives))
                {
                    continue;
                }

                // Visible tasks retain the existing fail-fast parsing contract. The earlier
                // event graph pass is deliberately tolerant so malformed hidden/modded tasks
                // cannot empty the complete player-facing index.
                var prerequisites = prerequisiteExtractor.Extract(
                    definition,
                    diagnostics.UnknownConditionTypes,
                    prepared.SerializedStartConditions);
                var rewards = AssembleRewards(definition);
                var taskDto = dtoAssembler.AssembleTask(
                    definition,
                    extractedObjectives,
                    prerequisites,
                    rewards,
                    _traderLocale.GetNickname(definition.TraderId),
                    eventMetadata) with
                {
                    Description = _displayNameResolver.TryGetGlobalLocaleValue($"{definition.TaskId} description", out var description)
                        && !string.IsNullOrWhiteSpace(description) ? description.Trim() : null,
                };

                totalObjectiveRoots += extractedObjectives.RootCount;
                totalObjectiveLeaves += extractedObjectives.LeafCount;
                builtTasks.Add(taskDto);
            }

            var finalizedTasks = dtoAssembler.FinalizeTaskOrdering(ApplyInferredMinLevels(builtTasks));
            sw.Stop();

            var dto = dtoAssembler.AssembleResponse(
                context.ApiVersion,
                finalizedTasks,
                totalObjectiveRoots,
                totalObjectiveLeaves,
                mapResolutionCounters,
                sw.ElapsedMilliseconds,
                activeLocaleCode);

            var success = tasksFromDb.Count > 0 && diagnostics.BuildErrors.Count == 0;
            diagnostics.Log(_logger);

            return new TaskIndexBuildResult(
                dto,
                diagnostics.UnknownConditionTypes,
                success,
                dto.IndexVersion);
        }
        catch (Exception ex)
        {
            // Never throw from the index builder—callers must always get a response.
            _logger.Error($"{NyxRaidCompanionMod.LogPrefix} Fatal error building task index (returning empty index): {ex}");

            var emptyStats = new TaskIndexStatsDto(TaskCount: 0, ObjectiveRootCount: 0, ObjectiveLeafCount: 0);
            var emptyHash = ComputeContentHash(context.ApiVersion, emptyStats, Array.Empty<TaskIndexTaskDto>(), _displayNameResolver.ActiveLocaleCode);

            var dto = new TaskIndexResponseDto(
                ApiVersion: context.ApiVersion,
                IndexVersion: emptyHash,
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                BuildDurationMs: 0,
                Stats: emptyStats,
                Tasks: []
            );

            return new TaskIndexBuildResult(dto, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), false, dto.IndexVersion);
        }
    }

    internal sealed class BuildDiagnostics
    {
        public Dictionary<string, int> UnknownConditionTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> BuildErrors { get; } = new(64);

        public List<string> EventGraphWarnings { get; } = new(16);

        public void Log(ISptLogger<NyxRaidCompanionMod> logger)
        {
            if (BuildErrors.Count > 0)
            {
                var top = string.Join(" | ", BuildErrors.Take(8));
                logger.Error($"{NyxRaidCompanionMod.LogPrefix} Task index build encountered {BuildErrors.Count} error(s). Top: {top}");
            }

            if (UnknownConditionTypes.Count > 0)
            {
                var unknownTop = string.Join(", ", UnknownConditionTypes
                    .OrderByDescending(kv => kv.Value)
                    .Take(10)
                    .Select(kv => $"{kv.Key}={kv.Value}"));
                logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Unknown condition types observed (count={UnknownConditionTypes.Count}). Top: {unknownTop}");
            }

            if (EventGraphWarnings.Count > 0)
            {
                var top = string.Join(" | ", EventGraphWarnings.Take(8));
                logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Event-chain graph skipped {EventGraphWarnings.Count} malformed condition root(s). Top: {top}");
            }
        }
    }

    internal IReadOnlyList<TaskLinkDto> ExtractTaskLinks(
        string taskId,
        IReadOnlyList<object?> startConditions,
        IReadOnlyList<object?> failConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new TaskConditionTreeScanner(this)
            .ExtractTaskLinks(taskId, startConditions, failConditions, unknownConditionTypes);
    }

    internal static IReadOnlyList<EventTaskGraphNode> BuildEventTaskGraphNodes(
        IEnumerable<TaskPreparedDefinitionBuildModel> preparedDefinitions)
    {
        return preparedDefinitions
            .Select(prepared => new EventTaskGraphNode(
                prepared.Definition.TaskId,
                prepared.EventPrerequisiteTaskIds
                    .Where(taskId => !string.IsNullOrWhiteSpace(taskId))
                    .Select(taskId => taskId.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(taskId => taskId, StringComparer.OrdinalIgnoreCase)
                    .ToArray()))
            .ToArray();
    }

    internal static IReadOnlyList<string> ExtractEventPrerequisiteTaskIds(
        string taskId,
        IReadOnlyList<object?> startConditions,
        Func<object, JsonElement> serialize,
        ICollection<string> warnings)
    {
        return SerializeAndScanStartConditions(taskId, startConditions, serialize, warnings).EventPrerequisiteTaskIds;
    }

    internal static (IReadOnlyList<string> EventPrerequisiteTaskIds, IReadOnlyList<JsonElement>? SerializedStartConditions) SerializeAndScanStartConditions(
        string taskId,
        IReadOnlyList<object?> startConditions,
        Func<object, JsonElement> serialize,
        ICollection<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(startConditions);
        ArgumentNullException.ThrowIfNull(serialize);
        ArgumentNullException.ThrowIfNull(warnings);

        var prerequisiteTaskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var serializedRoots = new List<JsonElement>(startConditions.Count);
        var allSerialized = true;

        for (var conditionIndex = 0; conditionIndex < startConditions.Count; conditionIndex++)
        {
            var condition = startConditions[conditionIndex];
            if (condition is null)
            {
                warnings.Add($"task={taskId}, start[{conditionIndex}]: null condition");
                allSerialized = false;
                continue;
            }

            try
            {
                var root = serialize(condition);
                serializedRoots.Add(root);
                ScanForTaskLinks(
                    root,
                    TaskLinkKinds.Prerequisite,
                    (kind, targetTaskId, _) =>
                    {
                        if (kind == TaskLinkKinds.Prerequisite)
                        {
                            prerequisiteTaskIds.Add(targetTaskId.Trim());
                        }
                    });
            }
            catch (Exception ex)
            {
                warnings.Add($"task={taskId}, start[{conditionIndex}]: {ex.Message}");
                allSerialized = false;
            }
        }

        var sortedPrereqs = prerequisiteTaskIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return (sortedPrereqs, allSerialized ? serializedRoots.ToArray() : null);
    }

    internal IReadOnlyList<TaskStartRequirementDto> ExtractStartRequirements(
        string taskId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new TaskConditionTreeScanner(this)
            .ExtractStartRequirements(taskId, startConditions, unknownConditionTypes);
    }

    internal IEnumerable<JsonElement> SafeSerializeConditionRoots(
        IReadOnlyList<object?> conditions,
        Dictionary<string, int> unknownConditionTypes,
        string taskId,
        string category)
    {
        return new TaskConditionTreeScanner(this)
            .SafeSerializeConditionRoots(conditions, unknownConditionTypes, taskId, category);
    }

    internal static void ScanForTaskLinks(JsonElement element, string kind, Action<string, string, IReadOnlyList<int>?> emit)
    {
        TaskConditionTreeScanner.ScanForTaskLinks(element, kind, emit);
    }

    internal static void ScanForStartRequirements(JsonElement element, Action<TaskStartRequirementDto> emit)
    {
        TaskConditionTreeScanner.ScanForStartRequirements(element, emit);
    }

    internal (int? MinSeconds, int? MaxSeconds) ExtractAcceptDelaySecondsRange(
        string taskId,
        IReadOnlyList<object?> startConditions,
        Dictionary<string, int> unknownConditionTypes)
    {
        return new TaskConditionTreeScanner(this)
            .ExtractAcceptDelaySecondsRange(taskId, startConditions, unknownConditionTypes);
    }

    internal static void ScanForAcceptDelayRanges(JsonElement element, Action<int, int> emit)
    {
        TaskConditionTreeScanner.ScanForAcceptDelayRanges(element, emit);
    }

    internal IReadOnlyList<TaskIndexObjectiveDto> FinalizeObjectives(
        string taskId,
        string? dbLocation,
        IReadOnlyList<TaskIndexObjectiveDto> objectives,
        MapResolutionCounters counters)
    {
        return new TaskObjectiveMapFinalizer(this)
            .Finalize(taskId, dbLocation, objectives, counters);
    }


    // SPT's JsonUtil preserves MongoId/ObjectId fields that System.Text.Json would flatten incorrectly.
    internal JsonElement SerializeToJsonElement(object value)
    {
        var json = _jsonUtil.Serialize(value) ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }


    internal string GetCurrentFilterSignature(string? selectedSide = null)
    {
        var side = selectedSide ?? GetSelectedProfileSideToken();
        var activeLocale = _displayNameResolver.ActiveLocaleCode;
        var effective = _seasonalVisibility.Resolve(_taskVisibility.Get()).Effective;
        var eventCatalogRevision = _eventTaskCatalogFile.GetClassificationSnapshot().Revision;

        return $"side={side}|locale={activeLocale}|eventCatalog={eventCatalogRevision}|other={(effective.OtherEvents ? "1" : "0")}|xmas={(effective.Christmas ? "1" : "0")}|hall={(effective.Halloween ? "1" : "0")}|mortar={(effective.MortarStrikes ? "1" : "0")}|arena={(effective.Arena ? "1" : "0")}";
    }

    internal string GetSelectedProfileSideToken(SelectedPmcProfileResult? resolved = null)
    {
        if (_profileSelection is null)
        {
            return "any";
        }

        try
        {
            if (resolved is not null)
            {
                return GetProfileFilterToken(resolved.Profile.Side, resolved.PmcData);
            }

            var selected = _profileSelection.ResolveSelected();
            if (string.IsNullOrWhiteSpace(selected.ProfileId))
            {
                return "any";
            }

            var selectedInfo = ProfileValueReader.GetObject(selected.PmcData, "Info");
            var selectedSide = ProfileValueReader.GetString(selectedInfo, "Side") ?? string.Empty;
            return GetProfileFilterToken(selectedSide, selected.PmcData);
        }
        catch
        {
            // If profile data isn't available yet during early startup, do not filter by side.
            return "any";
        }
    }

    internal static bool TaskContainsArenaObjectives(
        IReadOnlyList<TaskIndexObjectiveDto> objectives,
        IReadOnlyList<TaskIndexObjectiveDto> failObjectives)
    {
        static bool HasArenaMapId(TaskIndexObjectiveLeafDto leaf)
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

    private string? SelectTaskNameHint(string taskId, string? localeKeyOrName, string? taskName)
    {
        if (!string.IsNullOrWhiteSpace(localeKeyOrName))
        {
            var candidate = localeKeyOrName.Trim();
            if (_displayNameResolver.TryGetGlobalLocaleValue(candidate, out var resolved)
                && !string.IsNullOrWhiteSpace(resolved))
            {
                return candidate;
            }

            if (!LooksLikeTaskLocaleKey(candidate))
            {
                return candidate;
            }
        }

        if (!string.IsNullOrWhiteSpace(taskName))
        {
            return taskName.Trim();
        }

        return string.IsNullOrWhiteSpace(localeKeyOrName) ? taskId : localeKeyOrName.Trim();
    }

    private static bool LooksLikeTaskLocaleKey(string value)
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


    private static string GetProfileFilterToken(string side, object? pmc)
    {
        // The pipeline passes the same profile token to its cache and to the index build.
        var normalizedSide = NormalizeRequiredSide(side);
        var edition = ProfileValueReader.GetString(ProfileValueReader.GetObject(pmc, "Info"), "GameVersion");
        return string.IsNullOrWhiteSpace(edition) ? normalizedSide : $"{normalizedSide}|{edition.Trim().ToLowerInvariant()}";
    }

    internal static string NormalizeRequiredSide(string side)
    {
        // The SPT task model uses "Pmc" or "Scav".
        // Some datasets may use BEAR/USEC; we catalog them when present but do not infer.
        if (string.Equals(side, "Usec", StringComparison.OrdinalIgnoreCase)) return "usec";
        if (string.Equals(side, "Bear", StringComparison.OrdinalIgnoreCase)) return "bear";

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

    private TaskRewardBuildModel AssembleRewards(TaskDefinitionBuildModel definition)
    {
        JsonElement taskJson;
        try
        {
            taskJson = _rewardExtractor.SerializeTask(definition.Task, SerializeToJsonElement);
        }
        catch
        {
            taskJson = default;
        }

        var rewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskSuccessRewards(taskJson, definition.TraderId)
            : Array.Empty<TaskRewardDto>();
        var startedUnlockRewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskStartedUnlockRewards(taskJson, definition.TraderId)
            : Array.Empty<TaskRewardDto>();
        var derivedAssortRewards = _taskAssortUnlockIndex.GetRewardsForTask(definition.TaskId);
        var derivedServiceRewards = _taskServiceUnlockIndex.GetRewardsForTask(definition.TaskId);
        var derivedProductionRewards = _taskProductionUnlockIndex.GetRewardsForTask(definition.TaskId);
        rewards = _rewardExtractor.MergeRewards(
            rewards,
            startedUnlockRewards,
            derivedAssortRewards,
            derivedServiceRewards,
            derivedProductionRewards);

        var startingItems = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskStartedItemRewards(taskJson)
            : Array.Empty<TaskRewardDto>();

        var failRewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskFailRewards(taskJson, definition.TraderId)
            : Array.Empty<TaskRewardDto>();

        return new TaskRewardBuildModel(startingItems, rewards, failRewards);
    }

}
