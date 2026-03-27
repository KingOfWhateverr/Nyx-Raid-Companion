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
        var questRows = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.OrderBy(r => r.Order).ToList())
            .ToList();

        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var sections = new List<QuestBoardByTraderSectionModel>();
        var details = new List<QuestBoardByTraderDetailModel>();
        string? activeSectionKey = null;
        var activeSectionLabel = string.Empty;
        var currentQuests = new List<QuestBoardByTraderQuestListItemModel>();

        foreach (var objectiveRows in questRows)
        {
            var first = objectiveRows[0];
            var quest = first.Quest;
            var questId = quest.QuestId ?? string.Empty;
            var traderName = first.Trader.Name ?? "(Unknown trader)";
            var sectionKey = first.Trader.TraderId ?? string.Empty;
            var mapLabel = QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName);

            if (!string.Equals(activeSectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                if (activeSectionKey is not null)
                {
                    sections.Add(new QuestBoardByTraderSectionModel(activeSectionKey, activeSectionLabel, currentQuests));
                }

                activeSectionKey = sectionKey;
                activeSectionLabel = traderName;
                currentQuests = new List<QuestBoardByTraderQuestListItemModel>();
            }

            currentQuests.Add(new QuestBoardByTraderQuestListItemModel(
                PaneKey: questId,
                QuestId: questId,
                Title: quest.Title ?? "(Unknown quest)",
                TraderName: traderName,
                MapLabel: mapLabel,
                Side: quest.RequiredSide,
                MinLevel: quest.MinLevel,
                IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                ObjectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList()));

            var objectiveLines = BuildObjectiveLines(objectiveRows);
            details.Add(new QuestBoardByTraderDetailModel(
                PaneKey: questId,
                QuestId: questId,
                Title: quest.Title ?? "(Unknown quest)",
                TraderName: traderName,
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

        if (activeSectionKey is not null)
        {
            sections.Add(new QuestBoardByTraderSectionModel(activeSectionKey, activeSectionLabel, currentQuests));
        }

        return new QuestBoardByTraderRenderModel(labels, sections, details);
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
