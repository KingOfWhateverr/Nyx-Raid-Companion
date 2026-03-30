using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByTraderViewModelBuilder
{
    internal QuestBoardByTraderRenderModel Build(
        IReadOnlyList<Row> rows,
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var orderedRows = rows.OrderBy(r => r.Order).ToList();
        var questById = QuestBoardViewModelShared.BuildQuestById(orderedRows);
        var dependentsByQuestId = QuestBoardViewModelShared.BuildDependentsByQuestId(questById);
        var questRowsByQuestId = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Order).ToList(), StringComparer.OrdinalIgnoreCase);
        var questRows = questRowsByQuestId.Values
            .OrderBy(g => g[0].Order)
            .ToList();
        var btrFamilyPlansByQuestId = QuestBoardBtrVariantFamilySupport.BuildPlans(questRowsByQuestId);

        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var sections = new List<QuestBoardByTraderSectionModel>();
        var details = new List<QuestBoardByTraderDetailModel>();
        string? activeSectionKey = null;
        var activeSectionLabel = string.Empty;
        var currentQuests = new List<QuestBoardByTraderQuestListItemModel>();
        var emittedFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var objectiveRows in questRows)
        {
            var first = objectiveRows[0];
            var quest = first.Quest;
            var questId = quest.QuestId ?? string.Empty;
            var traderName = first.Trader.Name ?? "(Unknown trader)";
            var sectionKey = first.Trader.TraderId ?? string.Empty;

            if (!string.Equals(activeSectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                FlushSection(sections, ref activeSectionKey, ref activeSectionLabel, ref currentQuests);
                activeSectionKey = sectionKey;
                activeSectionLabel = traderName;
                currentQuests = new List<QuestBoardByTraderQuestListItemModel>();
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

                currentQuests.Add(BuildSummaryListItem(representativeRows, familyPlan, mapDisplayName));
                details.Add(BuildSummaryDetail(
                    representativeRows,
                    familyPlan,
                    questRowsByQuestId,
                    questById,
                    dependentsByQuestId,
                    labels,
                    isSpecialItemTpl));

                foreach (var familyQuestId in familyPlan.QuestIds)
                {
                    if (!questRowsByQuestId.TryGetValue(familyQuestId, out var familyRows) || familyRows.Count == 0)
                    {
                        continue;
                    }

                    currentQuests.Add(BuildConcreteListItem(familyRows, familyPlan, mapDisplayName));
                    details.Add(BuildConcreteDetail(
                        familyRows,
                        familyPlan,
                        questById,
                        dependentsByQuestId,
                        labels,
                        isSpecialItemTpl));
                }

                continue;
            }

            currentQuests.Add(BuildNormalListItem(objectiveRows, mapDisplayName));
            details.Add(BuildNormalDetail(objectiveRows, questById, dependentsByQuestId, labels, isSpecialItemTpl));
        }

        FlushSection(sections, ref activeSectionKey, ref activeSectionLabel, ref currentQuests);

        return new QuestBoardByTraderRenderModel(labels, sections, details);
    }

    private static void FlushSection(
        List<QuestBoardByTraderSectionModel> sections,
        ref string? activeSectionKey,
        ref string activeSectionLabel,
        ref List<QuestBoardByTraderQuestListItemModel> currentQuests)
    {
        if (activeSectionKey is null)
        {
            return;
        }

        sections.Add(new QuestBoardByTraderSectionModel(activeSectionKey, activeSectionLabel, currentQuests));
    }

    private static QuestBoardByTraderQuestListItemModel BuildNormalListItem(
        IReadOnlyList<Row> objectiveRows,
        Func<string, string> mapDisplayName)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: questId,
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            mapLabel: QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName),
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            objectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: new[] { questId });
    }

    private static QuestBoardByTraderQuestListItemModel BuildSummaryListItem(
        IReadOnlyList<Row> representativeRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        Func<string, string> mapDisplayName)
    {
        var first = representativeRows[0];
        var quest = first.Quest;
        return BuildQuestListItem(
            paneKey: familyPlan.SummaryPaneKey,
            questId: familyPlan.SummaryQuestId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            mapLabel: QuestBoardRenderHelpers.GetQuestMapSummaryLabel(representativeRows.Select(r => r.Objective), mapDisplayName),
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(familyPlan.SummaryQuestId),
            objectiveIds: representativeRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: familyPlan.QuestIds,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    private static QuestBoardByTraderQuestListItemModel BuildConcreteListItem(
        IReadOnlyList<Row> objectiveRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        Func<string, string> mapDisplayName)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: questId,
            questId: questId,
            title: quest.Title ?? "(Unknown quest)",
            traderName: first.Trader.Name ?? "(Unknown trader)",
            mapLabel: QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName),
            side: quest.RequiredSide,
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            objectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            statusQuestIds: new[] { questId },
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardByTraderQuestListItemModel BuildQuestListItem(
        string paneKey,
        string questId,
        string title,
        string traderName,
        string mapLabel,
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
            MapLabel: mapLabel,
            Side: side,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            ObjectiveIds: objectiveIds,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember);

    private static QuestBoardByTraderDetailModel BuildNormalDetail(
        IReadOnlyList<Row> objectiveRows,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectiveLines = BuildObjectiveLines(objectiveRows);

        return BuildQuestDetail(
            paneKey: questId,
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
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl),
            statusQuestIds: new[] { questId });
    }

    private static QuestBoardByTraderDetailModel BuildSummaryDetail(
        IReadOnlyList<Row> representativeRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl)
    {
        var first = representativeRows[0];
        var quest = first.Quest;
        var objectiveLines = BuildObjectiveLines(representativeRows);
        var familyQuests = familyPlan.QuestIds
            .Where(questById.ContainsKey)
            .Select(id => questById[id])
            .ToList();
        var rewardSets = familyQuests.Select(q => q.Rewards).ToList();
        var failConditions = familyQuests
            .SelectMany(q => QuestBoardViewModelShared.FlattenObjectives(q.FailConditions))
            .ToList();

        return BuildQuestDetail(
            paneKey: familyPlan.SummaryPaneKey,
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
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(rewardSets, isSpecialItemTpl),
            statusQuestIds: familyPlan.QuestIds,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    private static QuestBoardByTraderDetailModel BuildConcreteDetail(
        IReadOnlyList<Row> objectiveRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectiveLines = BuildObjectiveLines(objectiveRows);

        return BuildQuestDetail(
            paneKey: questId,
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
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl),
            statusQuestIds: new[] { questId },
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardByTraderDetailModel BuildQuestDetail(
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
        IReadOnlyList<QuestBoardObjectiveLineModel> objectives,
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

    private static IReadOnlyList<QuestBoardObjectiveLineModel> BuildObjectiveLines(IReadOnlyList<Row> objectiveRows)
    {
        var lines = new List<QuestBoardObjectiveLineModel>(objectiveRows.Count);
        for (var index = 0; index < objectiveRows.Count; index++)
        {
            var row = objectiveRows[index];
            lines.Add(new QuestBoardObjectiveLineModel(
                ObjectiveId: row.Objective.ObjectiveId ?? string.Empty,
                ConditionId: row.Objective.ConditionId ?? string.Empty,
                ObjectiveNumber: row.ObjectiveNumber ?? string.Empty,
                Map: row.Objective.Map,
                Text: row.Objective.ConditionText ?? "(No description)",
                IsOptional: row.IsOptional,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, objectiveRows.Count)));
        }

        return lines;
    }
}
