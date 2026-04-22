using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestGraphDetailFactory
{
    internal static List<QuestBoardQuestDetailModel> Build(
        IReadOnlyList<string> topo,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, GraphQuest> graphQuestById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var details = new List<QuestBoardQuestDetailModel>(topo.Count);
        foreach (var questId in topo)
        {
            if (!questById.TryGetValue(questId, out var quest)
                || !graphQuestById.TryGetValue(questId, out var graphQuest))
            {
                continue;
            }

            var objectives = BuildDetailObjectiveLines(quest.Objectives);
            var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);
            details.Add(QuestBoardViewModelShared.BuildQuestDetail(
                paneKey: questId,
                questId: questId,
                title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title, globalLocaleValue),
                traderName: graphQuest.TraderName,
                minLevel: quest.MinLevel,
                isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
                prerequisiteLabels: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
                failRuleGroups: QuestBoardViewModelShared.BuildFailRuleGroups(new[] { quest }, questById, globalLocaleValue),
                startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
                objectives: objectives,
                objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
                rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl, dependentUnlockRewards),
                statusQuestIds: new[] { questId }));
        }

        return details;
    }

    private static IReadOnlyList<QuestBoardQuestObjectiveLineModel> BuildDetailObjectiveLines(IReadOnlyList<QuestConditionNodeDto>? objectives)
    {
        var flattened = QuestBoardViewModelShared.FlattenObjectives(objectives).ToList();
        var lines = new List<QuestBoardQuestObjectiveLineModel>(flattened.Count);
        for (var index = 0; index < flattened.Count; index++)
        {
            var objective = flattened[index];
            lines.Add(new QuestBoardQuestObjectiveLineModel(
                ObjectiveId: objective.ObjectiveId ?? string.Empty,
                ConditionId: objective.ConditionId ?? string.Empty,
                ObjectiveNumber: (index + 1).ToString(CultureInfo.InvariantCulture),
                Map: objective.Map,
                Text: objective.ConditionText ?? "(No description)",
                IsOptional: false,
                IsOffMap: false,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, flattened.Count)));
        }

        return lines;
    }
}
