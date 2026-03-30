using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByMapViewModelBuilder
{
    private const string UnresolvedSectionKey = MapConstants.NoMapId;

    internal QuestBoardByMapRenderModel Build(
        IReadOnlyList<Row> rows,
        IReadOnlyList<Row> allRows,
        Func<string, string> mapDisplayName,
        string? selectedMapFilter,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var normalizedSelectedMap = QuestBoardRenderHelpers.NormalizeMapBucketId(selectedMapFilter);
        var orderedRows = rows.OrderBy(r => r.Order).ToList();
        var questById = QuestBoardViewModelShared.BuildQuestById(orderedRows);
        var dependentsByQuestId = QuestBoardViewModelShared.BuildDependentsByQuestId(questById);
        var questRowsByQuestId = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Order).ToList(), StringComparer.OrdinalIgnoreCase);
        var btrFamilyPlansByQuestId = QuestBoardBtrVariantFamilySupport.BuildPlans(questRowsByQuestId);

        var orderedQuestIds = questRowsByQuestId.Keys.ToList();
        var sectionsData = BuildMapSections(orderedQuestIds, questRowsByQuestId, mapDisplayName, normalizedSelectedMap);
        var objectiveNumberByQuestAndCondition = allRows
            .Where(r => !string.IsNullOrWhiteSpace(r.Quest.QuestId) && !string.IsNullOrWhiteSpace(r.Objective.ConditionId))
            .GroupBy(r => string.Concat(r.Quest.QuestId, "::", r.Objective.ConditionId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ObjectiveNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var sections = new List<QuestBoardByMapSectionModel>();
        var details = new List<QuestBoardByMapDetailModel>();

        foreach (var section in sectionsData)
        {
            var quests = new List<QuestBoardByMapQuestListItemModel>();
            var emittedFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var questId in section.QuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var objectiveRows) || objectiveRows.Count == 0)
                {
                    continue;
                }

                if (btrFamilyPlansByQuestId.TryGetValue(questId, out var familyPlan))
                {
                    if (!emittedFamilies.Add(familyPlan.FamilyKey))
                    {
                        continue;
                    }

                    var representativeRows = QuestBoardBtrVariantFamilySupport.GetRepresentativeRows(familyPlan, questRowsByQuestId);
                    if (representativeRows.Count == 0)
                    {
                        continue;
                    }

                    var activeMapKey = !string.IsNullOrWhiteSpace(normalizedSelectedMap)
                        ? normalizedSelectedMap!
                        : section.SectionKey;

                    quests.Add(BuildSummaryListItem(representativeRows, section.SectionKey, section.SectionLabel, familyPlan));
                    details.Add(BuildSummaryDetail(
                        representativeRows,
                        familyPlan,
                        questRowsByQuestId,
                        questById,
                        dependentsByQuestId,
                        labels,
                        isSpecialItemTpl,
                        objectiveNumberByQuestAndCondition,
                        activeMapKey));

                    foreach (var familyQuestId in familyPlan.QuestIds)
                    {
                        if (!questRowsByQuestId.TryGetValue(familyQuestId, out var familyRows) || familyRows.Count == 0)
                        {
                            continue;
                        }

                        quests.Add(BuildConcreteListItem(familyRows, section.SectionKey, section.SectionLabel, familyPlan));
                        details.Add(BuildConcreteDetail(
                            familyRows,
                            section.SectionKey,
                            familyPlan,
                            questById,
                            dependentsByQuestId,
                            labels,
                            isSpecialItemTpl,
                            objectiveNumberByQuestAndCondition,
                            activeMapKey));
                    }

                    continue;
                }

                quests.Add(BuildNormalListItem(objectiveRows, section.SectionKey, section.SectionLabel));

                var activeMapKeyForQuest = !string.IsNullOrWhiteSpace(normalizedSelectedMap)
                    ? normalizedSelectedMap!
                    : section.SectionKey;
                details.Add(BuildNormalDetail(
                    objectiveRows,
                    objectiveNumberByQuestAndCondition,
                    activeMapKeyForQuest,
                    questById,
                    dependentsByQuestId,
                    labels,
                    isSpecialItemTpl));
            }

            if (quests.Count > 0)
            {
                sections.Add(new QuestBoardByMapSectionModel(section.SectionKey, section.SectionLabel, quests));
            }
        }

        return new QuestBoardByMapRenderModel(labels, sections, details);
    }

    private static QuestBoardByMapQuestListItemModel BuildNormalListItem(IReadOnlyList<Row> objectiveRows, string sectionKey, string sectionLabel)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: string.Concat(sectionKey, "::", questId),
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            sectionLabel: sectionLabel,
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            objectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: new[] { questId });
    }

    private static QuestBoardByMapQuestListItemModel BuildSummaryListItem(
        IReadOnlyList<Row> representativeRows,
        string sectionKey,
        string sectionLabel,
        QuestBoardBtrVariantFamilyPlan familyPlan)
    {
        var first = representativeRows[0];
        var quest = first.Quest;
        return BuildQuestListItem(
            paneKey: string.Concat(sectionKey, "::", familyPlan.SummaryPaneKey),
            questId: familyPlan.SummaryQuestId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            sectionLabel: sectionLabel,
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(familyPlan.SummaryQuestId),
            objectiveIds: representativeRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: familyPlan.QuestIds,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    private static QuestBoardByMapQuestListItemModel BuildConcreteListItem(
        IReadOnlyList<Row> objectiveRows,
        string sectionKey,
        string sectionLabel,
        QuestBoardBtrVariantFamilyPlan familyPlan)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: string.Concat(sectionKey, "::", questId),
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            sectionLabel: sectionLabel,
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            objectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: new[] { questId },
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardByMapQuestListItemModel BuildQuestListItem(
        string paneKey,
        string questId,
        string title,
        string traderName,
        string sectionLabel,
        string? side,
        int? minLevel,
        bool isEventQuest,
        IReadOnlyList<string> objectiveIds,
        IReadOnlyList<string> statusQuestIds,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
        => new(
            PaneKey: paneKey,
            QuestId: questId,
            Title: title,
            TraderName: traderName,
            SectionLabel: sectionLabel,
            Side: side,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            ObjectiveIds: objectiveIds,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember);

    private static QuestBoardByMapDetailModel BuildNormalDetail(
        IReadOnlyList<Row> objectiveRows,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectives = BuildObjectiveLines(questId, quest.Objectives, objectiveNumberByQuestAndCondition, activeMapKey);
        return BuildQuestDetail(
            paneKey: string.Concat(activeMapKey, "::", questId),
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: ResolveQuestLabels(quest.PrerequisiteQuestIds, questById),
            unlockLabels: ResolveDependentLabels(questId, questById, dependentsByQuestId),
            failConditions: BuildFailConditionInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions)),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectives,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl),
            statusQuestIds: new[] { questId });
    }

    private static QuestBoardByMapDetailModel BuildSummaryDetail(
        IReadOnlyList<Row> representativeRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey)
    {
        var first = representativeRows[0];
        var quest = first.Quest;
        var familyQuests = familyPlan.QuestIds.Where(questById.ContainsKey).Select(id => questById[id]).ToList();
        var rewardSets = familyQuests.Select(q => q.Rewards).ToList();
        var failConditions = familyQuests.SelectMany(q => QuestBoardViewModelShared.FlattenObjectives(q.FailConditions)).ToList();
        var objectives = BuildObjectiveLines(familyPlan.SummaryQuestId, quest.Objectives, objectiveNumberByQuestAndCondition, activeMapKey);
        return BuildQuestDetail(
            paneKey: string.Concat(activeMapKey, "::", familyPlan.SummaryPaneKey),
            questId: familyPlan.SummaryQuestId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(familyPlan.SummaryQuestId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: ResolveQuestLabels(quest.PrerequisiteQuestIds, questById),
            unlockLabels: ResolveDependentLabels(familyPlan.SummaryQuestId, questById, dependentsByQuestId),
            failConditions: BuildFailConditionInfo(QuestBoardBtrVariantFamilySupport.GetDistinctFailConditions(failConditions)),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectives,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(rewardSets, isSpecialItemTpl),
            statusQuestIds: familyPlan.QuestIds,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    private static QuestBoardByMapDetailModel BuildConcreteDetail(
        IReadOnlyList<Row> objectiveRows,
        string sectionKey,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectives = BuildObjectiveLines(questId, quest.Objectives, objectiveNumberByQuestAndCondition, activeMapKey);
        return BuildQuestDetail(
            paneKey: string.Concat(sectionKey, "::", questId),
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: ResolveQuestLabels(quest.PrerequisiteQuestIds, questById),
            unlockLabels: ResolveDependentLabels(questId, questById, dependentsByQuestId),
            failConditions: BuildFailConditionInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions)),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectives,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl),
            statusQuestIds: new[] { questId },
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardByMapDetailModel BuildQuestDetail(
        string paneKey,
        string questId,
        string title,
        string traderName,
        int? minLevel,
        bool isEventQuest,
        string? startDelay,
        IReadOnlyList<string> prerequisiteLabels,
        IReadOnlyList<string> unlockLabels,
        IReadOnlyList<QuestBoardObjectiveInfoModel> failConditions,
        IReadOnlyList<QuestRewardDisplayModel> startingItems,
        IReadOnlyList<QuestBoardByMapObjectiveLineModel> objectives,
        string objectiveProgressSummary,
        IReadOnlyList<QuestRewardDisplayGroupModel> rewardGroups,
        IReadOnlyList<string> statusQuestIds,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
        => new(
            PaneKey: paneKey,
            QuestId: questId,
            Title: title,
            TraderName: traderName,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            StartDelay: startDelay,
            PrerequisiteLabels: prerequisiteLabels,
            UnlockLabels: unlockLabels,
            FailConditions: failConditions,
            StartingItems: startingItems,
            Objectives: objectives,
            ObjectiveProgressSummary: objectiveProgressSummary,
            RewardGroups: rewardGroups,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember);

    private static IReadOnlyList<string> ResolveQuestLabels(
        IReadOnlyList<string>? questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById)
        => (questIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Select(id => questById[id].Title ?? "(Unknown quest)")
            .ToList();

    private static IReadOnlyList<string> ResolveDependentLabels(
        string questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId)
    {
        if (!dependentsByQuestId.TryGetValue(questId, out var dependentList))
        {
            return Array.Empty<string>();
        }

        var sourceQuest = questById.TryGetValue(questId, out var resolvedSourceQuest)
            ? resolvedSourceQuest
            : null;
        var collapseBtrVariantFamilies = sourceQuest is not null
            && QuestBoardViewModelShared.CanCollapseBtrVariantFamily(sourceQuest);

        var dependentQuests = dependentList
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .Select(id => questById[id]);

        return collapseBtrVariantFamilies
            ? dependentQuests
                .GroupBy(GetDependentDisplayDedupKey, StringComparer.Ordinal)
                .OrderBy(g => g.First().Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First().Title ?? "(Unknown quest)")
                .ToList()
            : dependentQuests
                .OrderBy(q => q.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                .Select(q => q.Title ?? "(Unknown quest)")
                .ToList();
    }

    private static string GetDependentDisplayDedupKey(QuestBranchDto dependentQuest)
        => QuestBoardViewModelShared.CanCollapseBtrVariantFamily(dependentQuest)
           ? string.Concat("btr-family::", dependentQuest.QuestName)
           : dependentQuest.QuestId;

    private static IReadOnlyList<QuestBoardObjectiveInfoModel> BuildFailConditionInfo(IEnumerable<QuestConditionNodeDto> objectives)
        => QuestBoardBtrVariantFamilySupport.GetDistinctFailConditions(objectives)
            .Select(objective => new QuestBoardObjectiveInfoModel(
                QuestBoardViewModelShared.ResolveObjectiveMapName(objective.Map),
                objective.QuestType,
                objective.ConditionText ?? "(No description)"))
            .ToList();

    private static IReadOnlyList<QuestBoardByMapObjectiveLineModel> BuildObjectiveLines(
        string questId,
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey)
    {
        var lines = new List<QuestBoardByMapObjectiveLineModel>();
        var flattened = QuestBoardViewModelShared.FlattenObjectives(objectives).ToList();
        for (var index = 0; index < flattened.Count; index++)
        {
            var objective = flattened[index];
            var conditionId = objective.ConditionId ?? string.Empty;
            objectiveNumberByQuestAndCondition.TryGetValue(string.Concat(questId, "::", conditionId), out var objectiveNumber);

            var shouldApplyOffMapGray = !string.IsNullOrWhiteSpace(activeMapKey)
                && !string.Equals(activeMapKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(activeMapKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase);
            var isOffMap = shouldApplyOffMapGray && !ObjectiveContainsMapKey(objective.Map, activeMapKey);

            lines.Add(new QuestBoardByMapObjectiveLineModel(
                ObjectiveId: objective.ObjectiveId ?? string.Empty,
                ConditionId: conditionId,
                ObjectiveNumber: objectiveNumber ?? string.Empty,
                Map: objective.Map,
                Text: objective.ConditionText ?? "(No description)",
                IsOptional: string.IsNullOrWhiteSpace(objectiveNumber),
                IsOffMap: isOffMap,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, flattened.Count)));
        }

        return lines;
    }

    private static IReadOnlyList<(string SectionKey, string SectionLabel, List<string> QuestIds)> BuildMapSections(
        IReadOnlyList<string> orderedQuestIds,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        Func<string, string> mapDisplayName,
        string? normalizedSelectedMap)
    {
        if (!string.IsNullOrWhiteSpace(normalizedSelectedMap))
        {
            var selectedMapQuests = new List<string>();
            foreach (var questId in orderedQuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var questRows) || questRows.Count == 0)
                {
                    continue;
                }

                if (ComputeQuestCategoryKeys(questRows).Contains(normalizedSelectedMap, StringComparer.OrdinalIgnoreCase))
                {
                    selectedMapQuests.Add(questId);
                }
            }

            if (selectedMapQuests.Count > 0)
            {
                return new[]
                {
                    (normalizedSelectedMap, ResolveSectionLabel(normalizedSelectedMap, mapDisplayName), selectedMapQuests)
                };
            }
        }

        var questsBySection = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var questId in orderedQuestIds)
        {
            if (!questRowsByQuestId.TryGetValue(questId, out var questRows) || questRows.Count == 0)
            {
                continue;
            }

            foreach (var sectionKey in ComputeQuestCategoryKeys(questRows))
            {
                if (!questsBySection.TryGetValue(sectionKey, out var sectionQuestIds))
                {
                    sectionQuestIds = new List<string>();
                    questsBySection[sectionKey] = sectionQuestIds;
                }

                if (!sectionQuestIds.Contains(questId, StringComparer.OrdinalIgnoreCase))
                {
                    sectionQuestIds.Add(questId);
                }
            }
        }

        return questsBySection.Keys
            .OrderBy(GetSectionSortIndex)
            .ThenBy(key => ResolveSectionLabel(key, mapDisplayName), StringComparer.OrdinalIgnoreCase)
            .ThenBy(key => key, StringComparer.OrdinalIgnoreCase)
            .Where(key => questsBySection.TryGetValue(key, out var quests) && quests.Count > 0)
            .Select(key => (key, ResolveSectionLabel(key, mapDisplayName), questsBySection[key]))
            .ToList();
    }

    private static IEnumerable<string> ComputeQuestCategoryKeys(IReadOnlyList<Row> questRows)
    {
        var concreteMapKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAnyLocation = false;

        foreach (var row in questRows)
        {
            var map = row.Objective.Map;
            if (map is null)
            {
                continue;
            }

            if (map.Source == MapSource.Unresolved || map.Source == MapSource.CatalogUnavailable || map.Source == MapSource.Unknown)
            {
                continue;
            }

            var rawIds = new List<string>();
            if (!string.IsNullOrWhiteSpace(map.Id))
            {
                rawIds.Add(map.Id!);
            }

            if (map.Ids is not null)
            {
                rawIds.AddRange(map.Ids.Where(id => !string.IsNullOrWhiteSpace(id))!);
            }

            foreach (var rawId in rawIds)
            {
                var normalizedId = QuestBoardRenderHelpers.NormalizeMapBucketId(rawId) ?? rawId;
                if (string.Equals(normalizedId, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                {
                    hasAnyLocation = true;
                }
                else
                {
                    concreteMapKeys.Add(normalizedId);
                }
            }
        }

        if (concreteMapKeys.Count > 0)
        {
            return concreteMapKeys;
        }

        if (hasAnyLocation)
        {
            return new[] { MapConstants.AnyLocationId };
        }

        return new[] { UnresolvedSectionKey };
    }

    private static string ResolveSectionLabel(string sectionKey, Func<string, string> mapDisplayName)
        => string.Equals(sectionKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            ? "Any"
            : string.Equals(sectionKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)
                ? "Unassigned"
                : mapDisplayName(sectionKey);

    private static int GetSectionSortIndex(string sectionKey)
        => string.Equals(sectionKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            ? 998
            : string.Equals(sectionKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)
                ? 999
                : 0;

    private static bool ObjectiveContainsMapKey(MapRefDto? map, string activeMapKey)
    {
        if (map is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(map.Id)
            && string.Equals(QuestBoardRenderHelpers.NormalizeMapBucketId(map.Id) ?? map.Id, activeMapKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (map.Ids is null)
        {
            return false;
        }

        foreach (var mapId in map.Ids)
        {
            if (string.Equals(QuestBoardRenderHelpers.NormalizeMapBucketId(mapId) ?? mapId, activeMapKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
