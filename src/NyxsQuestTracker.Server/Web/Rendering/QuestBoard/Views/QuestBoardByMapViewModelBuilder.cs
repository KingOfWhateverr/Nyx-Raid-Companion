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

        var sectionsData = BuildMapSections(questRowsByQuestId.Keys.ToList(), questRowsByQuestId, mapDisplayName, normalizedSelectedMap);
        var objectiveNumberByQuestAndCondition = allRows
            .Where(r => !string.IsNullOrWhiteSpace(r.Quest.QuestId) && !string.IsNullOrWhiteSpace(r.Objective.ConditionId))
            .GroupBy(r => string.Concat(r.Quest.QuestId, "::", r.Objective.ConditionId), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().ObjectiveNumber ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var sections = new List<QuestBoardByMapSectionModel>();
        var details = new List<QuestBoardQuestDetailModel>();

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

                    quests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateSummary(
                        representativeRows,
                        paneKey: string.Concat(section.SectionKey, "::", familyPlan.SummaryPaneKey),
                        contextLabel: section.SectionLabel,
                        familyPlan,
                        globalLocaleValue)));
                    details.Add(QuestBoardQuestDetailFactory.CreateSummary(
                        representativeRows,
                        paneKey: string.Concat(activeMapKey, "::", familyPlan.SummaryPaneKey),
                        objectives: BuildMapObjectiveLines(
                            familyPlan.SummaryQuestId,
                            representativeRows[0].Quest.Objectives,
                            objectiveNumberByQuestAndCondition,
                            activeMapKey),
                        familyPlan,
                        questById,
                        dependentsByQuestId,
                        labels,
                        isSpecialItemTpl,
                        globalLocaleValue));

                    foreach (var familyQuestId in familyPlan.QuestIds)
                    {
                        if (!questRowsByQuestId.TryGetValue(familyQuestId, out var familyRows) || familyRows.Count == 0)
                        {
                            continue;
                        }

                        quests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateConcrete(
                            familyRows,
                            paneKey: string.Concat(section.SectionKey, "::", familyQuestId),
                            contextLabel: section.SectionLabel,
                            familyPlan,
                            globalLocaleValue)));
                        details.Add(QuestBoardQuestDetailFactory.CreateConcrete(
                            familyRows,
                            paneKey: string.Concat(section.SectionKey, "::", familyQuestId),
                            objectives: BuildMapObjectiveLines(
                                familyQuestId,
                                familyRows[0].Quest.Objectives,
                                objectiveNumberByQuestAndCondition,
                                activeMapKey),
                            familyPlan,
                            questById,
                            dependentsByQuestId,
                            labels,
                            isSpecialItemTpl,
                            globalLocaleValue));
                    }

                    continue;
                }

                var activeMapKeyForQuest = !string.IsNullOrWhiteSpace(normalizedSelectedMap)
                    ? normalizedSelectedMap!
                    : section.SectionKey;

                quests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateNormal(
                    objectiveRows,
                    paneKey: string.Concat(section.SectionKey, "::", questId),
                    contextLabel: section.SectionLabel,
                    globalLocaleValue)));
                details.Add(QuestBoardQuestDetailFactory.CreateNormal(
                    objectiveRows,
                    paneKey: string.Concat(activeMapKeyForQuest, "::", questId),
                    objectives: BuildMapObjectiveLines(
                        questId,
                        objectiveRows[0].Quest.Objectives,
                        objectiveNumberByQuestAndCondition,
                        activeMapKeyForQuest),
                    questById,
                    dependentsByQuestId,
                    labels,
                    isSpecialItemTpl,
                    globalLocaleValue));
            }

            if (quests.Count > 0)
            {
                sections.Add(new QuestBoardByMapSectionModel(section.SectionKey, section.SectionLabel, quests));
            }
        }

        return new QuestBoardByMapRenderModel(labels, sections, details);
    }

    private static IReadOnlyList<QuestBoardQuestObjectiveLineModel> BuildMapObjectiveLines(
        string questId,
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey)
        => QuestBoardObjectiveLineFactory.CreateFromQuestObjectives(
            questId,
            objectives,
            objectiveNumberByQuestAndCondition,
            activeMapKey,
            UnresolvedSectionKey);

    private static QuestBoardByMapQuestListItemModel ToQuestListItem(QuestBoardQuestListItemData item)
        => new(
            PaneKey: item.PaneKey,
            QuestId: item.QuestId,
            Title: item.Title,
            TraderName: item.TraderName,
            SectionLabel: item.ContextLabel,
            Side: item.Side,
            MinLevel: item.MinLevel,
            IsEventQuest: item.IsEventQuest,
            ObjectiveIds: item.ObjectiveIds,
            StatusQuestIds: item.StatusQuestIds,
            BtrVariantFamilyKey: item.BtrVariantFamilyKey,
            IsBtrVariantFamilySummary: item.IsBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: item.IsBtrVariantFamilyMember);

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
}
