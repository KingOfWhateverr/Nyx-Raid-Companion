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
        string? selectedMapFilter)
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
                    Objectives: BuildObjectiveLines(questId, quest.Objectives, objectiveNumberByQuestAndCondition, activeMapKey),
                    Rewards: BuildRewards(quest.Rewards)));
            }

            if (quests.Count > 0)
            {
                sections.Add(new QuestBoardByMapSectionModel(section.SectionKey, section.SectionLabel, quests));
            }
        }

        return new QuestBoardByMapRenderModel(sections, details);
    }

    private static IReadOnlyList<QuestBoardByMapObjectiveLineModel> BuildObjectiveLines(
        string questId,
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey)
    {
        var lines = new List<QuestBoardByMapObjectiveLineModel>();
        foreach (var objective in QuestBoardViewModelShared.FlattenObjectives(objectives))
        {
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
                IsOffMap: isOffMap));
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

    private static IReadOnlyList<QuestRewardDisplayModel> BuildRewards(IReadOnlyList<QuestRewardDto>? rewards)
    {
        if (rewards is null || rewards.Count == 0)
        {
            return Array.Empty<QuestRewardDisplayModel>();
        }

        return rewards.Select(reward =>
        {
            var label = reward.Label ?? string.Empty;
            var amount = QuestBoardViewModelShared.FormatRewardAmount(reward.Amount);
            if (string.IsNullOrWhiteSpace(amount))
            {
                amount = QuestBoardViewModelShared.TryExtractTraderRepAmount(label) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(amount))
                {
                    label = QuestBoardViewModelShared.RemoveTraderRepAmount(label);
                }
            }

            return new QuestRewardDisplayModel(amount, label);
        }).ToList();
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
                rawIds.Add(map.Id);
            }

            if (map.Ids is not null)
            {
                rawIds.AddRange(map.Ids.Where(id => !string.IsNullOrWhiteSpace(id))!);
            }

            var normalizedIds = rawIds
                .Select(id => QuestBoardRenderHelpers.NormalizeMapBucketId(id) ?? id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedIds.Count == 0)
            {
                continue;
            }

            if (normalizedIds.Any(id => string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                || (map.Source == MapSource.MultipleMaps && normalizedIds.Count >= 3))
            {
                hasAnyLocation = true;
                continue;
            }

            foreach (var normalizedId in normalizedIds)
            {
                if (!string.Equals(normalizedId, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapKeys.Add(normalizedId);
                }
            }
        }

        if (concreteMapKeys.Count > 1)
        {
            foreach (var key in concreteMapKeys.OrderBy(MapIdentityRegistry.GetUiOrderIndex).ThenBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                yield return key;
            }

            yield break;
        }

        if (concreteMapKeys.Count == 1)
        {
            yield return concreteMapKeys.First();
            yield break;
        }

        yield return hasAnyLocation ? MapConstants.AnyLocationId : UnresolvedSectionKey;
    }

    private static int GetSectionSortIndex(string key)
    {
        if (string.Equals(key, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 3;
        if (string.Equals(key, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 3;
        if (string.Equals(key, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 6;
        if (string.Equals(key, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 5;
        if (string.Equals(key, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 4;
        if (string.Equals(key, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 3;
        if (string.Equals(key, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 2;
        if (string.Equals(key, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)) return int.MaxValue - 1;
        if (string.Equals(key, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)) return int.MaxValue;
        return MapIdentityRegistry.GetUiOrderIndex(key);
    }

    private static string ResolveSectionLabel(string key, Func<string, string> mapDisplayName)
    {
        if (string.Equals(key, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) return MapConstants.AnyLocationName;
        if (string.Equals(key, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)) return MapConstants.SkillName;
        if (string.Equals(key, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)) return MapConstants.QuestName;
        if (string.Equals(key, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)) return MapConstants.LoyaltyName;
        if (string.Equals(key, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)) return MapConstants.GunsmithName;
        if (string.Equals(key, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)) return MapConstants.SellName;
        if (string.Equals(key, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)) return MapConstants.EquipmentName;
        if (string.Equals(key, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)) return MapConstants.HandInName;
        if (string.Equals(key, UnresolvedSectionKey, StringComparison.OrdinalIgnoreCase)) return MapConstants.NoMapName;
        return QuestBoardRenderHelpers.GetMapBucketLabel(key, mapDisplayName);
    }

    private static IEnumerable<string> ObjectiveMapKeys(MapRefDto? map)
    {
        if (map is null)
        {
            yield return UnresolvedSectionKey;
            yield break;
        }

        var rawIds = new List<string>();
        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            rawIds.Add(map.Id);
        }

        if (map.Ids is not null)
        {
            rawIds.AddRange(map.Ids.Where(id => !string.IsNullOrWhiteSpace(id))!);
        }

        if (rawIds.Count == 0)
        {
            yield return UnresolvedSectionKey;
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawId in rawIds)
        {
            var normalized = QuestBoardRenderHelpers.NormalizeMapBucketId(rawId) ?? rawId;
            if (string.Equals(normalized, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
            {
                normalized = UnresolvedSectionKey;
            }

            if (seen.Add(normalized))
            {
                yield return normalized;
            }
        }
    }

    private static bool ObjectiveContainsMapKey(MapRefDto? map, string sectionKey)
        => ObjectiveMapKeys(map).Any(k => string.Equals(k, sectionKey, StringComparison.OrdinalIgnoreCase));
}
