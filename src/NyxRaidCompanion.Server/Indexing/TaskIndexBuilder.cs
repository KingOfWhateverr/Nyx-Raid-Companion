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
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Spt.Tables;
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
    private readonly TemplateTable? _templates;
    private readonly TradersTable? _traders;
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
    internal readonly TaskKeyCatalog? _taskKeyCatalog;
    internal readonly TaskMapOverrideCatalog? _taskMapOverrideCatalog;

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
        SptDisplayNameResolver displayNameResolver,
        TaskKeyCatalog? taskKeyCatalog = null,
        TaskMapOverrideCatalog? taskMapOverrideCatalog = null,
        TemplateTable? templates = null,
        TradersTable? traders = null)
    {
        _templates = templates;
        _traders = traders;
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
        _taskKeyCatalog = taskKeyCatalog;
        _taskMapOverrideCatalog = taskMapOverrideCatalog;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<int, int>>? BuildTraderLoyaltyMinLevels(TradersTable? traders)
    {
        if (traders is null || traders.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<string, IReadOnlyDictionary<int, int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (traderMongoId, trader) in traders)
        {
            var loyaltyLevels = trader?.Base?.LoyaltyLevels;
            if (loyaltyLevels is null || loyaltyLevels.Count == 0)
            {
                continue;
            }

            var byLevel = new Dictionary<int, int>();
            for (var i = 0; i < loyaltyLevels.Count; i++)
            {
                var minLevel = loyaltyLevels[i]?.MinLevel ?? 0;
                if (minLevel > 1)
                {
                    byLevel[i + 1] = minLevel;
                }
            }

            if (byLevel.Count > 0)
            {
                map[traderMongoId.ToString()] = byLevel;
            }
        }

        return map.Count > 0 ? map : null;
    }

    private IReadOnlyDictionary<string, IReadOnlyList<TaskRewardDto>> BuildDerivedAchievementRewardsByTaskId(TemplateTable? templates)
    {
        const string collectorTaskId = "5c51aac186f77432ea65c552";
        const string kappaPathAchievementId = "664f1f8768508d74604bf556";

        var result = new Dictionary<string, List<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        var achievements = templates?.Achievements;
        if (achievements is null || achievements.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        void AddLink(string taskId, string achievementId)
        {
            if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(achievementId))
            {
                return;
            }

            if (!result.TryGetValue(taskId, out var list))
            {
                list = [];
                result[taskId] = list;
            }

            if (!list.Any(r => string.Equals(r.SourceItemTpl, achievementId, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(_rewardExtractor.BuildAchievementRewardById(achievementId));
            }
        }

        foreach (var achievement in achievements)
        {
            var achId = achievement?.Id.ToString();
            if (string.IsNullOrWhiteSpace(achId))
            {
                continue;
            }

            if (string.Equals(achId, kappaPathAchievementId, StringComparison.OrdinalIgnoreCase))
            {
                AddLink(collectorTaskId, achId);
                continue;
            }

            var finishConditions = achievement?.Conditions?.AvailableForFinish;
            if (finishConditions is not { Count: 1 })
            {
                continue;
            }

            var cond = finishConditions[0];
            if (!string.Equals(cond?.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var statuses = cond?.Status;
            if (statuses is null || !statuses.Any(static s => (int)s == 4))
            {
                continue;
            }

            var targetId = cond?.Target?.Item;
            if (string.IsNullOrWhiteSpace(targetId) && cond?.Target?.List is { Count: 1 } listTarget)
            {
                targetId = listTarget[0];
            }

            if (!string.IsNullOrWhiteSpace(targetId))
            {
                AddLink(targetId.Trim(), achId.Trim());
            }
        }

        return result.ToDictionary(
            static kv => kv.Key,
            static kv => (IReadOnlyList<TaskRewardDto>)kv.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    internal TaskIndexBuildResult Build(
        TaskIndexBuildContext context,
        string? selectedSide = null,
        string? selectedProfileId = null,
        bool invalidateSharedCatalogs = true)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            if (invalidateSharedCatalogs)
            {
                _displayNameResolver.RefreshLocaleSnapshot();
                _taskAssortUnlockIndex.Invalidate();
                _taskServiceUnlockIndex.Invalidate();
                _taskKeyCatalog?.Invalidate();
                _taskMapOverrideCatalog?.Invalidate();
                InvalidateDelayChecksumCache();
            }

            var activeLocaleCode = _displayNameResolver.ActiveLocaleCode;
            _taskProductionUnlockIndex.Refresh(selectedProfileId);
            var taskKeyCatalogHash = _taskKeyCatalog?.GetContentHash();
            var mapOverrideCatalogHash = _taskMapOverrideCatalog?.GetContentHash();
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
            var taskNameHintsById = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawQuest in tasksFromDb)
            {
                if (rawQuest is null)
                {
                    continue;
                }

                try
                {
                    var rawId = rawQuest.Id.ToString();
                    if (!string.IsNullOrWhiteSpace(rawId))
                    {
                        taskNameHintsById[rawId] = SelectTaskNameHint(rawId, rawQuest.Name, TryGetLegacyQuestName(rawQuest));
                    }
                }
                catch
                {
                    // Malformed quest entries are isolated and logged during projection below.
                }
            }

            var builtTasks = new List<TaskIndexTaskDto>(tasksFromDb.Count);
            var profileFilter = (selectedSide ?? GetSelectedProfileSideToken()).Split('|', 2);
            var profileSide = NormalizeRequiredSide(profileFilter[0]);
            var profileEdition = profileFilter.Length > 1 ? profileFilter[1] : null;
            var visibility = _seasonalVisibility.Resolve(_taskVisibility.Get()).Effective;
            var taskConfig = _taskConfig.GetOrLoad();
            var chains = new Dictionary<string, (string Id, string? Name)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (chain, members) in _templates?.QuestChains?.Elements ?? [])
            {
                var id = chain.ToString();
                // SPT supplies ordered members, but vanilla chains have no separate title.
                _displayNameResolver.TryGetGlobalLocaleValue($"{id} name", out var title);
                if (string.IsNullOrWhiteSpace(title) && members is { Count: > 0 })
                {
                    foreach (var member in members)
                    {
                        var name = _displayNameResolver.TaskNameOrId(member.ToString(), null);
                        if (name != member.ToString())
                        {
                            title = name.Split(" - ", 2, StringSplitOptions.TrimEntries)[0];
                            break;
                        }
                    }
                }

                foreach (var member in members ?? [])
                {
                    chains.TryAdd(member.ToString(), (id, string.IsNullOrWhiteSpace(title) ? null : title));
                }
            }

            var totalObjectiveRoots = 0;
            var totalObjectiveLeaves = 0;
            var faultedTaskCount = 0;
            var cleanTaskCount = 0;

            // Do not apply profile or event visibility while projecting definitions. Event
            // membership is derived from the complete prerequisite graph, including tasks
            // that will not be visible for the selected profile.
            var preparedDefinitions = new List<TaskPreparedDefinitionBuildModel>(tasksFromDb.Count);
            foreach (var task in tasksFromDb)
            {
                if (task is null)
                {
                    faultedTaskCount++;
                    var nullMsg = "Skipped null quest entry in raw quest source.";
                    diagnostics.TaskIsolationWarnings.Add(nullMsg);
                    _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {nullMsg}");
                    continue;
                }

                try
                {
                    if (!definitionProjector.Include(task, taskConfig)) continue;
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
                catch (Exception ex)
                {
                    faultedTaskCount++;
                    var rawTaskId = TryFormatRawQuestId(task);
                    var msg = $"Skipped malformed task during definition projection (taskId={rawTaskId}): {ex.Message}";
                    diagnostics.TaskIsolationWarnings.Add(msg);
                    _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
                }
            }

            var eventClassification = EventTaskChainClassifier.Classify(
                BuildEventTaskGraphNodes(preparedDefinitions),
                eventCatalog);
            var editionDisallowedTaskIds = ComputeEditionDisallowedTaskIds(
                preparedDefinitions,
                taskConfig.AllowsEdition,
                profileEdition);

            // Detect unnamed 24-hex internal bridge quests (e.g. EFT 1.0 Mechanic/BTR chain steps missing
            // notDisplayedQuest=true) so we exclude them from the UI while preserving A -> hidden -> B edges.
            var unnamedBridgePrereqs = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var prepared in preparedDefinitions)
            {
                var def = prepared.Definition;
                if (IsUnnamedInternalBridgeQuest(def))
                {
                    unnamedBridgePrereqs[def.TaskId] = prepared.EventPrerequisiteTaskIds;
                }
            }

            var questPools = BuildQuestPoolCatalog(preparedDefinitions, unnamedBridgePrereqs);

            var derivedAchievementsByTaskId = BuildDerivedAchievementRewardsByTaskId(_templates);
            var prerequisiteGroupsByTaskId = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var prepared in preparedDefinitions)
            {
                var definition = prepared.Definition;
                if (unnamedBridgePrereqs.ContainsKey(definition.TaskId))
                {
                    continue;
                }
                if (prepared.SerializedStartConditions is not null && !string.IsNullOrWhiteSpace(definition.TaskId))
                {
                    var extractedGroups = TaskConditionTreeScanner.ExtractPrerequisiteGroups(prepared.SerializedStartConditions);
                    prerequisiteGroupsByTaskId[definition.TaskId] = unnamedBridgePrereqs.Count > 0
                        ? BridgePrerequisiteGroups(extractedGroups, unnamedBridgePrereqs)
                        : extractedGroups;
                }

                eventClassification.MetadataByTaskId.TryGetValue(definition.TaskId, out var eventMetadata);

                if (editionDisallowedTaskIds.Contains(definition.TaskId)
                    || !TaskIndexVisibilityFilter.ShouldInclude(
                        definition.RequiredSide,
                        profileSide,
                        eventMetadata,
                        visibility))
                {
                    continue;
                }

                try
                {
                    var buildErrorsBeforeTask = diagnostics.BuildErrors.Count;
                    var warningsBeforeTask = diagnostics.TaskIsolationWarnings.Count;
                    var taskMapCounters = new MapResolutionCounters();

                    var extractedObjectives = objectiveExtractor.Extract(
                        definition,
                        taskNameHintsById,
                        taskMapCounters,
                        diagnostics);

                    if (!visibility.Arena && TaskContainsArenaObjectives(extractedObjectives.Objectives, extractedObjectives.FailObjectives))
                    {
                        continue;
                    }

                    var prerequisites = prerequisiteExtractor.Extract(
                        definition,
                        diagnostics.UnknownConditionTypes,
                        prepared.SerializedStartConditions);
                    if (unnamedBridgePrereqs.Count > 0)
                    {
                        prerequisites = BridgeUnnamedPrerequisites(prerequisites, unnamedBridgePrereqs);
                    }
                    var (questPool, poolStartReqs) = ResolveTaskQuestPool(
                        definition,
                        prepared.SerializedStartConditions,
                        questPools);
                    if (poolStartReqs.Count > 0)
                    {
                        prerequisites = prerequisites with
                        {
                            StartRequirements = prerequisites.StartRequirements.Concat(poolStartReqs).Distinct().ToArray(),
                        };
                    }
                    if (taskConfig.HiddenVariableGates.TryGetValue(definition.TaskId, out var hidden))
                    {
                        var extra = TaskConditionTreeScanner.HiddenRequirements(hidden, profileSide,
                            id =>
                            {
                                var name = _displayNameResolver.TaskNameOrId(id, null);
                                return name == id ? "the required task" : name;
                            },
                            _traderLocale.GetNickname);
                        prerequisites = prerequisites with
                        {
                            StartRequirements = prerequisites.StartRequirements.Concat(extra).Distinct().ToArray(),
                        };
                    }
                    chains.TryGetValue(definition.TaskId, out var chainInfo);
                    taskConfig.QuestLocationUnlocks.TryGetValue(definition.TaskId, out var unlockedMap);
                    derivedAchievementsByTaskId.TryGetValue(definition.TaskId, out var derivedAchievements);
                    var rewards = AssembleRewards(definition, profileEdition, unlockedMap, derivedAchievements, selectedProfileId);
                    var taskDto = dtoAssembler.AssembleTask(
                        definition,
                        extractedObjectives,
                        prerequisites,
                        rewards,
                        _traderLocale.GetNickname(definition.TraderId),
                        eventMetadata) with
                    {
                        ChainId = chainInfo.Id,
                        ChainName = chainInfo.Name,
                        Description = _displayNameResolver.TaskDescriptionOrNull(definition.TaskId),
                        QuestPool = questPool,
                    };

                    mapResolutionCounters.MergeFrom(taskMapCounters);
                    totalObjectiveRoots += extractedObjectives.RootCount;
                    totalObjectiveLeaves += extractedObjectives.LeafCount;
                    builtTasks.Add(taskDto);

                    if (diagnostics.BuildErrors.Count == buildErrorsBeforeTask
                        && diagnostics.TaskIsolationWarnings.Count == warningsBeforeTask)
                    {
                        cleanTaskCount++;
                    }
                }
                catch (Exception ex)
                {
                    faultedTaskCount++;
                    var msg = $"Skipped malformed task during index extraction (taskId={definition.TaskId}): {ex.Message}";
                    diagnostics.TaskIsolationWarnings.Add(msg);
                    _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
                }
            }

            var traderLoyaltyMinLevels = BuildTraderLoyaltyMinLevels(_traders);
            var finalizedTasks = dtoAssembler.FinalizeTaskOrdering(
                ApplyInferredMinLevels(builtTasks, prerequisiteGroupsByTaskId, traderLoyaltyMinLevels));
            sw.Stop();

            var dto = dtoAssembler.AssembleResponse(
                context.ApiVersion,
                finalizedTasks,
                totalObjectiveRoots,
                totalObjectiveLeaves,
                mapResolutionCounters,
                sw.ElapsedMilliseconds,
                activeLocaleCode,
                taskKeyCatalogHash,
                mapOverrideCatalogHash);

            var hasAnyFault = faultedTaskCount > 0
                || diagnostics.BuildErrors.Count > 0
                || diagnostics.TaskIsolationWarnings.Count > 0;
            var success = tasksFromDb.Count > 0 && (cleanTaskCount > 0 || !hasAnyFault);
            diagnostics.Log(_logger, success);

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
            var emptyHash = ComputeContentHash(
                context.ApiVersion,
                emptyStats,
                Array.Empty<TaskIndexTaskDto>(),
                _displayNameResolver.ActiveLocaleCode,
                _taskKeyCatalog?.GetContentHash(),
                _taskMapOverrideCatalog?.GetContentHash());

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

    private bool IsUnnamedInternalBridgeQuest(TaskDefinitionBuildModel definition)
    {
        var taskId = definition.TaskId;
        if (string.IsNullOrWhiteSpace(taskId) || taskId.Length != 24 || !taskId.All(Uri.IsHexDigit))
        {
            return false;
        }

        if (!string.Equals(definition.DisplayTaskName, taskId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var internalName = (definition.InternalTaskName ?? string.Empty).Trim();
        var hasMeaningfulInternalName = !string.IsNullOrWhiteSpace(internalName)
            && !string.Equals(internalName, taskId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(internalName, $"{taskId} name", StringComparison.OrdinalIgnoreCase);
        if (hasMeaningfulInternalName)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(_displayNameResolver.TaskDescriptionOrNull(taskId));
    }

    private static List<string> ResolveVisibleBridgeAncestors(
        string hiddenTaskId,
        IReadOnlyDictionary<string, IReadOnlyList<string>> unnamedBridgePrereqs)
    {
        var resolved = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { hiddenTaskId };
        var queue = new Queue<string>();
        queue.Enqueue(hiddenTaskId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!unnamedBridgePrereqs.TryGetValue(current, out var parents))
            {
                continue;
            }

            foreach (var parent in parents)
            {
                if (string.IsNullOrWhiteSpace(parent) || !visited.Add(parent))
                {
                    continue;
                }

                if (unnamedBridgePrereqs.ContainsKey(parent))
                {
                    queue.Enqueue(parent);
                }
                else
                {
                    resolved.Add(parent);
                }
            }
        }

        return resolved;
    }

    private static IReadOnlyList<IReadOnlyList<string>> BridgePrerequisiteGroups(
        IReadOnlyList<IReadOnlyList<string>> groups,
        IReadOnlyDictionary<string, IReadOnlyList<string>> unnamedBridgePrereqs)
    {
        var changed = false;
        var remapped = new List<IReadOnlyList<string>>(groups.Count);
        foreach (var group in groups)
        {
            var nextGroup = new List<string>(group.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prereqId in group)
            {
                if (unnamedBridgePrereqs.ContainsKey(prereqId))
                {
                    changed = true;
                    foreach (var ancestor in ResolveVisibleBridgeAncestors(prereqId, unnamedBridgePrereqs))
                    {
                        if (seen.Add(ancestor))
                        {
                            nextGroup.Add(ancestor);
                        }
                    }
                }
                else if (seen.Add(prereqId))
                {
                    nextGroup.Add(prereqId);
                }
            }

            if (nextGroup.Count > 0)
            {
                remapped.Add(nextGroup);
            }
        }

        return changed ? remapped : groups;
    }

    internal static TaskPrerequisiteBuildModel BridgeUnnamedPrerequisites(
        TaskPrerequisiteBuildModel prerequisites,
        IReadOnlyDictionary<string, IReadOnlyList<string>> unnamedBridgePrereqs)
    {
        if (unnamedBridgePrereqs.Count == 0)
        {
            return prerequisites;
        }

        var linksChanged = false;
        var nextLinks = new List<TaskLinkDto>(prerequisites.Links.Count);
        var linkDedupe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddLink(TaskLinkDto link)
        {
            var key = link.TargetStatuses is null
                ? $"{link.Kind}:{link.TargetTaskId}"
                : $"{link.Kind}:{link.TargetTaskId}:{string.Join(',', link.TargetStatuses)}";
            if (linkDedupe.Add(key))
            {
                nextLinks.Add(link);
            }
        }

        foreach (var link in prerequisites.Links)
        {
            if (string.Equals(link.Kind, TaskLinkKinds.Prerequisite, StringComparison.OrdinalIgnoreCase)
                && unnamedBridgePrereqs.ContainsKey(link.TargetTaskId))
            {
                linksChanged = true;
                foreach (var ancestor in ResolveVisibleBridgeAncestors(link.TargetTaskId, unnamedBridgePrereqs))
                {
                    AddLink(link with { TargetTaskId = ancestor });
                }
            }
            else
            {
                AddLink(link);
            }
        }

        var reqsChanged = false;
        var nextReqs = new List<TaskStartRequirementDto>(prerequisites.StartRequirements.Count);
        foreach (var req in prerequisites.StartRequirements)
        {
            if (string.Equals(req.Kind, "Task", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(req.TaskId)
                && unnamedBridgePrereqs.ContainsKey(req.TaskId))
            {
                reqsChanged = true;
                foreach (var ancestor in ResolveVisibleBridgeAncestors(req.TaskId, unnamedBridgePrereqs))
                {
                    nextReqs.Add(req with { TaskId = ancestor });
                }
            }
            else
            {
                nextReqs.Add(req);
            }
        }

        if (!linksChanged && !reqsChanged)
        {
            return prerequisites;
        }

        return prerequisites with
        {
            Links = nextLinks,
            StartRequirements = nextReqs.Distinct().ToArray(),
        };
    }

    internal sealed record QuestPoolMeta(
        string PoolId,
        string TraderId,
        int LoyaltyLevel,
        HashSet<string> MemberTaskIds);

    internal sealed record QuestPoolCatalog(
        Dictionary<string, QuestPoolMeta> PoolById,
        Dictionary<string, QuestPoolMeta> PoolByMemberTaskId);

    internal QuestPoolCatalog BuildQuestPoolCatalog(
        IReadOnlyList<TaskPreparedDefinitionBuildModel> preparedDefinitions,
        IReadOnlyDictionary<string, IReadOnlyList<string>> unnamedBridgePrereqs)
    {
        var poolById = new Dictionary<string, QuestPoolMeta>(StringComparer.OrdinalIgnoreCase);
        var poolByMember = new Dictionary<string, QuestPoolMeta>(StringComparer.OrdinalIgnoreCase);
        if (_templates?.QuestVariables is null)
        {
            return new QuestPoolCatalog(poolById, poolByMember);
        }

        var preparedById = new Dictionary<string, TaskPreparedDefinitionBuildModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var prepared in preparedDefinitions)
        {
            if (!unnamedBridgePrereqs.ContainsKey(prepared.Definition.TaskId))
            {
                preparedById.TryAdd(prepared.Definition.TaskId, prepared);
            }
        }

        JsonElement root;
        try
        {
            root = SerializeToJsonElement(_templates.QuestVariables);
        }
        catch
        {
            return new QuestPoolCatalog(poolById, poolByMember);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return new QuestPoolCatalog(poolById, poolByMember);
        }

        foreach (var entry in root.EnumerateObject())
        {
            var poolId = entry.Name.Trim();
            if (string.IsNullOrWhiteSpace(poolId) || entry.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!entry.Value.TryGetProperty("quests", out var questsProp) || questsProp.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var members = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var traderCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var questEntry in questsProp.EnumerateObject())
            {
                var qid = questEntry.Name.Trim();
                if (!preparedById.TryGetValue(qid, out var prepared))
                {
                    continue;
                }

                members.Add(qid);
                var traderId = prepared.Definition.TraderId;
                if (!string.IsNullOrWhiteSpace(traderId))
                {
                    traderCounts[traderId] = traderCounts.GetValueOrDefault(traderId) + 1;
                }
            }

            // Skip empty/singleton pools or multi-trader story scratch pools.
            if (members.Count < 2 || traderCounts.Count != 1)
            {
                continue;
            }

            var ownerTraderId = traderCounts.Keys.First();
            var loyaltyLevel = 1;
            foreach (var qid in members)
            {
                var startRoots = preparedById[qid].SerializedStartConditions;
                if (startRoots is null)
                {
                    continue;
                }

                var hasPoolCondition = ReadGlobalVariableStartConditions(startRoots)
                    .Any(c => string.Equals(c.TargetId, poolId, StringComparison.OrdinalIgnoreCase));
                if (hasPoolCondition)
                {
                    continue;
                }

                foreach (var rootCond in startRoots)
                {
                    TaskConditionTreeScanner.ScanForStartRequirements(rootCond, req =>
                    {
                        if (string.Equals(req.Kind, "TraderLoyalty", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(req.TraderId, ownerTraderId, StringComparison.OrdinalIgnoreCase)
                            && req.Value is >= 2 and <= 4)
                        {
                            loyaltyLevel = Math.Max(loyaltyLevel, (int)Math.Round(req.Value.Value));
                        }
                    });
                }
            }

            var meta = new QuestPoolMeta(poolId, ownerTraderId, loyaltyLevel, members);
            poolById[poolId] = meta;
            foreach (var qid in members)
            {
                poolByMember.TryAdd(qid, meta);
            }
        }

        return new QuestPoolCatalog(poolById, poolByMember);
    }

    internal (TaskQuestPoolDto? QuestPool, IReadOnlyList<TaskStartRequirementDto> PoolStartRequirements) ResolveTaskQuestPool(
        TaskDefinitionBuildModel definition,
        IReadOnlyList<JsonElement>? serializedStartConditions,
        QuestPoolCatalog catalog)
    {
        if (catalog.PoolById.Count == 0)
        {
            return (null, Array.Empty<TaskStartRequirementDto>());
        }

        var gvvConditions = serializedStartConditions is null
            ? []
            : ReadGlobalVariableStartConditions(serializedStartConditions);

        var startReqs = new List<TaskStartRequirementDto>();
        QuestPoolMeta? sameTraderRequiredPool = null;
        var sameTraderWaveThreshold = 0;

        foreach (var cond in gvvConditions)
        {
            if (!catalog.PoolById.TryGetValue(cond.TargetId, out var pool))
            {
                continue;
            }

            var threshold = Math.Max(1, (int)Math.Round(cond.Value));
            var traderName = _traderLocale.GetNickname(pool.TraderId);
            if (string.IsNullOrWhiteSpace(traderName))
            {
                traderName = pool.TraderId;
            }

            var label = $"Complete {threshold} {traderName} LL{pool.LoyaltyLevel} {(threshold == 1 ? "task" : "tasks")}";
            startReqs.Add(new TaskStartRequirementDto(
                Kind: "GlobalVariableValue",
                CompareMethod: cond.CompareMethod,
                Value: threshold,
                TraderId: pool.TraderId,
                TargetId: pool.PoolId,
                Label: label));

            if (string.Equals(definition.TraderId, pool.TraderId, StringComparison.OrdinalIgnoreCase))
            {
                sameTraderRequiredPool = pool;
                sameTraderWaveThreshold = Math.Max(sameTraderWaveThreshold, threshold);
            }
        }

        if (catalog.PoolByMemberTaskId.TryGetValue(definition.TaskId, out var memberPool))
        {
            var waveThreshold = 0;
            foreach (var cond in gvvConditions)
            {
                if (string.Equals(cond.TargetId, memberPool.PoolId, StringComparison.OrdinalIgnoreCase))
                {
                    waveThreshold = Math.Max(waveThreshold, (int)Math.Round(cond.Value));
                }
            }

            return (new TaskQuestPoolDto(
                PoolId: memberPool.PoolId,
                TraderId: memberPool.TraderId,
                LoyaltyLevel: memberPool.LoyaltyLevel,
                WaveThreshold: waveThreshold,
                PoolTaskCount: memberPool.MemberTaskIds.Count,
                IsMember: true), startReqs);
        }

        if (sameTraderRequiredPool is not null)
        {
            return (new TaskQuestPoolDto(
                PoolId: sameTraderRequiredPool.PoolId,
                TraderId: sameTraderRequiredPool.TraderId,
                LoyaltyLevel: sameTraderRequiredPool.LoyaltyLevel,
                WaveThreshold: sameTraderWaveThreshold,
                PoolTaskCount: sameTraderRequiredPool.MemberTaskIds.Count,
                IsMember: false), startReqs);
        }

        return (null, startReqs);
    }

    internal static List<(string TargetId, string? CompareMethod, double Value)> ReadGlobalVariableStartConditions(
        IReadOnlyList<JsonElement> startRoots)
    {
        var results = new List<(string, string?, double)>();
        void Scan(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var ct = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "conditionType");
                if (string.Equals(ct, "GlobalVariableValue", StringComparison.OrdinalIgnoreCase))
                {
                    var target = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "target");
                    var val = TaskIndexJsonElementReader.TryGetDoubleIgnoreCase(element, "value");
                    if (!string.IsNullOrWhiteSpace(target) && val.HasValue)
                    {
                        var cmp = TaskIndexJsonElementReader.TryGetStringIgnoreCase(element, "compareMethod");
                        results.Add((target.Trim(), string.IsNullOrWhiteSpace(cmp) ? null : cmp.Trim(), val.Value));
                    }
                }

                foreach (var prop in element.EnumerateObject())
                {
                    Scan(prop.Value);
                }
                return;
            }

            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Scan(item);
                }
            }
        }

        foreach (var root in startRoots)
        {
            Scan(root);
        }
        return results;
    }

    internal sealed class BuildDiagnostics
    {
        public Dictionary<string, int> UnknownConditionTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> BuildErrors { get; } = new(64);

        public List<string> EventGraphWarnings { get; } = new(16);

        public List<string> TaskIsolationWarnings { get; } = new(16);

        public void Log(ISptLogger<NyxRaidCompanionMod> logger)
            => Log(logger, buildSucceeded: true);

        public void Log(ISptLogger<NyxRaidCompanionMod> logger, bool buildSucceeded)
        {
            if (BuildErrors.Count > 0)
            {
                var top = string.Join(" | ", BuildErrors.Take(8));
                if (buildSucceeded)
                {
                    logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Task index build isolated {BuildErrors.Count} condition error(s). Top: {top}");
                }
                else
                {
                    logger.Error($"{NyxRaidCompanionMod.LogPrefix} Task index build encountered {BuildErrors.Count} error(s). Top: {top}");
                }
            }

            if (TaskIsolationWarnings.Count > 0)
            {
                var top = string.Join(" | ", TaskIsolationWarnings.Take(8));
                logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Task index isolated {TaskIsolationWarnings.Count} malformed task fault(s). Top: {top}");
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

    internal static HashSet<string> ComputeEditionDisallowedTaskIds(
        IReadOnlyList<TaskPreparedDefinitionBuildModel> preparedDefinitions,
        Func<string, string?, bool> allowsEdition,
        string? profileEdition)
    {
        var disallowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (preparedDefinitions.Count == 0)
        {
            return disallowed;
        }

        var positivePrereqGroupsByTaskId = new Dictionary<string, List<IReadOnlyList<string>>>(
            preparedDefinitions.Count,
            StringComparer.OrdinalIgnoreCase);

        foreach (var prepared in preparedDefinitions)
        {
            var taskId = prepared.Definition.TaskId;
            if (string.IsNullOrWhiteSpace(taskId))
            {
                continue;
            }

            if (!allowsEdition(taskId, profileEdition))
            {
                disallowed.Add(taskId);
            }

            var groups = new List<IReadOnlyList<string>>();
            if (prepared.SerializedStartConditions is not null)
            {
                foreach (var root in prepared.SerializedStartConditions)
                {
                    TaskConditionTreeScanner.ScanForPositiveQuestPrerequisites(root, targets => groups.Add(targets));
                }
            }
            else if (prepared.EventPrerequisiteTaskIds.Count > 0)
            {
                foreach (var prereqId in prepared.EventPrerequisiteTaskIds)
                {
                    if (!string.IsNullOrWhiteSpace(prereqId))
                    {
                        groups.Add(new[] { prereqId.Trim() });
                    }
                }
            }

            if (groups.Count > 0)
            {
                positivePrereqGroupsByTaskId[taskId] = groups;
            }
        }

        if (disallowed.Count == 0)
        {
            return disallowed;
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (taskId, groups) in positivePrereqGroupsByTaskId)
            {
                if (disallowed.Contains(taskId))
                {
                    continue;
                }

                for (var i = 0; i < groups.Count; i++)
                {
                    var targets = groups[i];
                    if (targets.Count > 0 && targets.All(targetId => disallowed.Contains(targetId)))
                    {
                        disallowed.Add(taskId);
                        changed = true;
                        break;
                    }
                }
            }
        }

        return disallowed;
    }

    private static string TryFormatRawQuestId(SptQuest task)
    {
        try
        {
            var id = task.Id.ToString();
            return string.IsNullOrWhiteSpace(id) ? "<empty>" : id;
        }
        catch
        {
            return "<unknown>";
        }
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


    internal string GetCurrentFilterSignature(string? selectedSide = null, string? selectedProfileId = null)
    {
        var side = selectedSide ?? GetSelectedProfileSideToken();
        var activeLocale = _displayNameResolver.ActiveLocaleCode;
        var effective = _seasonalVisibility.Resolve(_taskVisibility.Get()).Effective;
        var eventCatalogRevision = _eventTaskCatalogFile.GetClassificationSnapshot().Revision;

        var signature = $"side={side}|locale={activeLocale}|eventCatalog={eventCatalogRevision}|other={(effective.OtherEvents ? "1" : "0")}|xmas={(effective.Christmas ? "1" : "0")}|hall={(effective.Halloween ? "1" : "0")}|mortar={(effective.MortarStrikes ? "1" : "0")}|arena={(effective.Arena ? "1" : "0")}";
        if (_taskKeyCatalog is not null)
        {
            signature += $"|keys={_taskKeyCatalog.GetContentHash()}";
        }

        if (_taskMapOverrideCatalog is not null)
        {
            signature += $"|mapOverrides={_taskMapOverrideCatalog.GetContentHash()}";
        }

        if (_taskProductionUnlockIndex is not null
            && _taskProductionUnlockIndex.TryGetProfileProductionOverrideVersion(selectedProfileId, out var hcmVersion))
        {
            signature += $"|hcm={hcmVersion}";
        }

        if (TryComputeTaskDelayChecksum(out var delayChecksum))
        {
            signature += $"|delays={delayChecksum}";
        }

        return signature;
    }

    private const long DelayChecksumCacheTtlMs = 2_000;
    private readonly object _delayChecksumGate = new();
    private long _delayChecksumCachedAtMs;
    private bool _delayChecksumHasValue;
    private int _delayChecksumValue;

    internal void InvalidateDelayChecksumCache()
    {
        lock (_delayChecksumGate)
        {
            _delayChecksumCachedAtMs = 0;
        }
    }

    private bool TryComputeTaskDelayChecksum(out int checksum)
    {
        var nowTick = Environment.TickCount64;
        lock (_delayChecksumGate)
        {
            if (_delayChecksumCachedAtMs > 0 && (nowTick - _delayChecksumCachedAtMs) < DelayChecksumCacheTtlMs)
            {
                checksum = _delayChecksumValue;
                return _delayChecksumHasValue;
            }
        }

        var hasEntries = false;
        var hash = new HashCode();

        try
        {
            var hiddenGates = _taskConfig?.GetOrLoad().HiddenVariableGates;
            if (hiddenGates is { Count: > 0 })
            {
                hasEntries = true;
                hash.Add(hiddenGates.Count);
                foreach (var (gateId, gate) in hiddenGates)
                {
                    hash.Add(gateId, StringComparer.OrdinalIgnoreCase);
                    hash.Add(gate?.Delay);
                }
            }

            if (_templates?.Quests is { Count: > 0 } quests)
            {
                foreach (var (questId, quest) in quests)
                {
                    var startConditions = quest?.Conditions?.AvailableForStart;
                    if (startConditions is null)
                    {
                        continue;
                    }

                    for (var i = 0; i < startConditions.Count; i++)
                    {
                        var delay = startConditions[i]?.AvailableAfter;
                        if (delay.HasValue)
                        {
                            hasEntries = true;
                            hash.Add(questId);
                            hash.Add(delay.Value);
                        }
                    }
                }
            }
        }
        catch
        {
            // Optional live config inspection for time-gate delay mutations (e.g. TimeGates).
        }

        var computed = hasEntries ? hash.ToHashCode() : 0;
        lock (_delayChecksumGate)
        {
            _delayChecksumCachedAtMs = nowTick;
            _delayChecksumHasValue = hasEntries;
            _delayChecksumValue = computed;
        }

        checksum = computed;
        return hasEntries;
    }

    internal string? GetDefaultSelectedProfileId()
    {
        if (_profileSelection is null)
        {
            return null;
        }

        try
        {
            var pid = _profileSelection.ResolveSelected().ProfileId;
            return string.IsNullOrWhiteSpace(pid) ? null : pid;
        }
        catch
        {
            return null;
        }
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
                var resolvedToken = GetProfileFilterToken(resolved.Profile.Side, resolved.PmcData);
                if (!string.IsNullOrWhiteSpace(resolved.ProfileId)
                    || !string.Equals(resolvedToken, "any", StringComparison.OrdinalIgnoreCase))
                {
                    return resolvedToken;
                }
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

        _ = failObjectives;
        return objectives.Any(o => o.Leaves.Any(HasArenaMapId));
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


    internal static string GetProfileFilterToken(SelectedPmcProfileResult? resolved)
    {
        if (resolved is null)
        {
            return "any";
        }

        return GetProfileFilterToken(resolved.Profile.Side, resolved.PmcData);
    }

    internal static string GetProfileFilterToken(string? side, object? pmc)
    {
        // The pipeline passes the same profile token to its cache and to the index build.
        var normalizedSide = NormalizeRequiredSide(side ?? string.Empty);
        var edition = ProfileValueReader.GetString(ProfileValueReader.GetObject(pmc, "Info"), "GameVersion");
        return GetProfileFilterToken(normalizedSide, edition);
    }

    internal static string GetProfileFilterToken(string? side, string? edition)
    {
        var normalizedSide = NormalizeRequiredSide(side ?? string.Empty);
        return string.IsNullOrWhiteSpace(edition)
            ? normalizedSide
            : $"{normalizedSide}|{edition.Trim().ToLowerInvariant()}";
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
        var mapId = MapIdentityRegistry.TryResolveCanonicalId(rawId) ?? rawId;

        // Second: resolve MongoId -> map shortname when known.
        if (MapIdentityRegistry.TryResolveCanonicalIdFromMongoId(mapId, out var mongoMapId) && !string.IsNullOrWhiteSpace(mongoMapId))
        {
            mapId = mongoMapId;
        }

        // Resolve localized map display name from the active global locale.
        var pretty = mapLocale?.GetDisplayName(mapId) ?? map.Name;

        return map with { Id = mapId, Name = pretty };
    }

    private TaskRewardBuildModel AssembleRewards(
        TaskDefinitionBuildModel definition,
        string? profileEdition,
        string? unlockedMap,
        IReadOnlyList<TaskRewardDto>? derivedAchievements = null,
        string? selectedProfileId = null)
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

        var rejectedProductionTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskSuccessRewards(taskJson, definition.TraderId, profileEdition, rejectedProductionTpls)
            : Array.Empty<TaskRewardDto>();
        var startedUnlockRewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskStartedUnlockRewards(taskJson, definition.TraderId, profileEdition, rejectedProductionTpls)
            : Array.Empty<TaskRewardDto>();
        if (rejectedProductionTpls.Count > 0)
        {
            foreach (var accepted in rewards.Concat(startedUnlockRewards))
            {
                if (string.Equals(accepted.Type, "ProductionScheme", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(accepted.SourceItemTpl))
                {
                    rejectedProductionTpls.Remove(accepted.SourceItemTpl.Trim());
                }
            }
        }

        var derivedAssortRewards = _taskAssortUnlockIndex.GetRewardsForTask(definition.TaskId);
        var derivedServiceRewards = _taskServiceUnlockIndex.GetRewardsForTask(definition.TaskId);
        var derivedProductionRewards = _taskProductionUnlockIndex.GetRewardsForTask(definition.TaskId, profileEdition, selectedProfileId);
        if (rejectedProductionTpls.Count > 0 && derivedProductionRewards.Count > 0)
        {
            derivedProductionRewards = derivedProductionRewards
                .Where(r => string.IsNullOrWhiteSpace(r.SourceItemTpl)
                    || !rejectedProductionTpls.Contains(r.SourceItemTpl.Trim()))
                .ToArray();
        }

        rewards = _rewardExtractor.MergeRewards(
            rewards,
            startedUnlockRewards,
            derivedAssortRewards,
            derivedServiceRewards,
            derivedProductionRewards,
            derivedAchievements,
            string.IsNullOrWhiteSpace(unlockedMap) ? [] : [_rewardExtractor.LocationUnlock(unlockedMap)]);

        var startingItems = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskStartedItemRewards(taskJson, profileEdition)
            : Array.Empty<TaskRewardDto>();

        var failRewards = taskJson.ValueKind == JsonValueKind.Object
            ? _rewardExtractor.ExtractTaskFailRewards(taskJson, definition.TraderId, profileEdition)
            : Array.Empty<TaskRewardDto>();

        return new TaskRewardBuildModel(startingItems, rewards, failRewards);
    }

}
