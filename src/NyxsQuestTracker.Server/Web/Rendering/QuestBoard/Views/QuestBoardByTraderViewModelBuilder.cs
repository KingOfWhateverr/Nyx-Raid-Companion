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
        var details = new List<QuestBoardQuestDetailModel>();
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

                currentQuests.Add(BuildSummaryListItem(representativeRows, familyPlan, mapDisplayName, globalLocaleValue));
                details.Add(BuildSummaryDetail(
                    representativeRows,
                    familyPlan,
                    questRowsByQuestId,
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

                    currentQuests.Add(BuildConcreteListItem(familyRows, familyPlan, mapDisplayName, globalLocaleValue));
                    details.Add(BuildConcreteDetail(
                        familyRows,
                        familyPlan,
                        questById,
                        dependentsByQuestId,
                        labels,
                        isSpecialItemTpl,
                        globalLocaleValue));
                }

                continue;
            }

            currentQuests.Add(BuildNormalListItem(objectiveRows, mapDisplayName, globalLocaleValue));
            details.Add(BuildNormalDetail(objectiveRows, questById, dependentsByQuestId, labels, isSpecialItemTpl, globalLocaleValue));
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
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: questId,
            questId: questId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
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
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue)
    {
        var first = representativeRows[0];
        var quest = first.Quest;
        return BuildQuestListItem(
            paneKey: familyPlan.SummaryPaneKey,
            questId: familyPlan.SummaryQuestId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(familyPlan.SummaryQuestId, quest.Title ?? quest.QuestName, globalLocaleValue),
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
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        return BuildQuestListItem(
            paneKey: questId,
            questId: questId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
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

    private static QuestBoardQuestDetailModel BuildNormalDetail(
        IReadOnlyList<Row> objectiveRows,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectiveLines = BuildObjectiveLines(objectiveRows);
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);

        return QuestBoardViewModelShared.BuildQuestDetail(
            paneKey: questId,
            questId: questId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
            failConditions: QuestBoardViewModelShared.BuildFailConditionInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions), globalLocaleValue),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl, dependentUnlockRewards),
            statusQuestIds: new[] { questId });
    }

    private static QuestBoardQuestDetailModel BuildSummaryDetail(
        IReadOnlyList<Row> representativeRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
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
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(familyPlan.SummaryQuestId, questById, dependentsByQuestId, globalLocaleValue);

        return QuestBoardViewModelShared.BuildQuestDetail(
            paneKey: familyPlan.SummaryPaneKey,
            questId: familyPlan.SummaryQuestId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(familyPlan.SummaryQuestId, quest.Title ?? quest.QuestName, globalLocaleValue),
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(familyPlan.SummaryQuestId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
            failConditions: QuestBoardViewModelShared.BuildFailConditionInfo(QuestBoardBtrVariantFamilySupport.GetDistinctFailConditions(failConditions), globalLocaleValue),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(rewardSets, isSpecialItemTpl, dependentUnlockRewards, "Unlocks"),
            statusQuestIds: familyPlan.QuestIds,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    private static QuestBoardQuestDetailModel BuildConcreteDetail(
        IReadOnlyList<Row> objectiveRows,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;
        var objectiveLines = BuildObjectiveLines(objectiveRows);
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);

        return QuestBoardViewModelShared.BuildQuestDetail(
            paneKey: questId,
            questId: questId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
            traderName: first.Trader.Name ?? "(Unknown trader)",
            minLevel: quest.MinLevel,
            isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisiteLabels: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
            failConditions: QuestBoardViewModelShared.BuildFailConditionInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions), globalLocaleValue),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectiveLines,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectiveLines.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl, dependentUnlockRewards),
            statusQuestIds: new[] { questId },
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static IReadOnlyList<QuestBoardQuestObjectiveLineModel> BuildObjectiveLines(IReadOnlyList<Row> objectiveRows)
    {
        var lines = new List<QuestBoardQuestObjectiveLineModel>(objectiveRows.Count);
        for (var index = 0; index < objectiveRows.Count; index++)
        {
            var row = objectiveRows[index];
            lines.Add(new QuestBoardQuestObjectiveLineModel(
                ObjectiveId: row.Objective.ObjectiveId ?? string.Empty,
                ConditionId: row.Objective.ConditionId ?? string.Empty,
                ObjectiveNumber: row.ObjectiveNumber ?? string.Empty,
                Map: row.Objective.Map,
                Text: row.Objective.ConditionText ?? "(No description)",
                IsOptional: row.IsOptional,
                IsOffMap: false,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, objectiveRows.Count)));
        }

        return lines;
    }
}
