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
            foreach (var questId in section.QuestIds)
            {
                if (!questRowsByQuestId.TryGetValue(questId, out var objectiveRows) || objectiveRows.Count == 0)
                {
                    continue;
                }

                var first = objectiveRows[0];
                var quest = first.Quest;
                var paneKey = string.Concat(section.SectionKey, "::", questId);
                var activeMapKey = !string.IsNullOrWhiteSpace(normalizedSelectedMap)
                    ? normalizedSelectedMap!
                    : section.SectionKey;

                quests.Add(new QuestBoardByMapQuestListItemModel(
                    PaneKey: paneKey,
                    QuestId: questId,
                    Title: quest.Title ?? "(Unknown quest)",
                    TraderName: first.Trader.Name ?? "(Unknown trader)",
                    SectionLabel: section.SectionLabel,
                    Side: quest.RequiredSide,
                    MinLevel: quest.MinLevel,
                    IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                    ObjectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList()));

                var objectiveLines = BuildObjectiveLines(questId, quest.Objectives, objectiveNumberByQuestAndCondition, activeMapKey);
                details.Add(new QuestBoardByMapDetailModel(
                    PaneKey: paneKey,
                    QuestId: questId,
                    Title: quest.Title ?? "(Unknown quest)",
                    TraderName: first.Trader.Name ?? "(Unknown trader)",
                    MinLevel: quest.MinLevel,
                    IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                    StartDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
                    PrerequisiteLabels: ResolveQuestLabels(quest.PrerequisiteQuestIds, questById),
                    UnlockLabels: ResolveDependentLabels(questId, questById, dependentsByQuestId),
                    FailConditions: BuildObjectiveInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions)),
                    StartingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
                    Objectives: objectiveLines,
                    ObjectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
                    Rewards: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.Rewards, isSpecialItemTpl)));
            }

            if (quests.Count > 0)
            {
                sections.Add(new QuestBoardByMapSectionModel(section.SectionKey, section.SectionLabel, quests));
            }
        }

        return new QuestBoardByMapRenderModel(labels, sections, details);
    }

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
        => dependentsByQuestId.TryGetValue(questId, out var dependentList)
            ? dependentList
                .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .Select(id => questById[id].Title ?? "(Unknown quest)")
                .ToList()
            : Array.Empty<string>();

    private static IReadOnlyList<QuestBoardObjectiveInfoModel> BuildObjectiveInfo(IEnumerable<QuestConditionNodeDto> objectives)
        => objectives
            .Select(objective => new QuestBoardObjectiveInfoModel(
                QuestBoardViewModelShared.ResolveObjectiveMapName(objective.Map),
                objective.QuestType,
                objective.ConditionText ?? "(No description)"))
            .ToList();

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
                    continue;
                }

                concreteMapKeys.Add(normalizedId);
            }
        }

        if (concreteMapKeys.Count > 0)
        {
            foreach (var key in concreteMapKeys)
            {
                yield return key;
            }

            yield break;
        }

        if (hasAnyLocation)
        {
            yield return MapConstants.AnyLocationId;
            yield break;
        }

        yield return UnresolvedSectionKey;
    }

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

        return map.Ids.Any(id => string.Equals(QuestBoardRenderHelpers.NormalizeMapBucketId(id) ?? id, activeMapKey, StringComparison.OrdinalIgnoreCase));
    }

    private static int GetSectionSortIndex(string sectionKey)
    {
        if (string.Equals(sectionKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) return 0;
        if (string.Equals(sectionKey, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)) return 1;
        if (string.Equals(sectionKey, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)) return 2;
        if (string.Equals(sectionKey, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)) return 3;
        if (string.Equals(sectionKey, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)) return 4;
        if (string.Equals(sectionKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)) return 5;
        if (string.Equals(sectionKey, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)) return 6;
        if (string.Equals(sectionKey, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)) return 7;
        return 100 + MapIdentityRegistry.GetUiOrderIndex(sectionKey);
    }

    private static string ResolveSectionLabel(string sectionKey, Func<string, string> mapDisplayName)
    {
        if (string.Equals(sectionKey, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase))
        {
            return "No Location";
        }

        return mapDisplayName(sectionKey);
    }
}
