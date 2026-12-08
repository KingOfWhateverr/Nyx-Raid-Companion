using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardQuestDetailFactory
{
    private const string UnknownTraderName = "(Unknown trader)";
    private const string SummarySupplementalHeading = "Unlocks";

    internal static QuestBoardQuestDetailModel CreateNormal(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var quest = objectiveRows[0].Quest;
        var questId = quest.QuestId ?? string.Empty;
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);

        return Create(
            objectiveRows: objectiveRows,
            paneKey: paneKey,
            questId: questId,
            objectives: objectives,
            questById: questById,
            failRuleQuests: new[] { quest },
            rewardSets: new[] { quest.Rewards },
            statusQuestIds: new[] { questId },
            labels: labels,
            isSpecialItemTpl: isSpecialItemTpl,
            globalLocaleValue: globalLocaleValue,
            supplementalRewards: dependentUnlockRewards);
    }

    internal static QuestBoardQuestDetailModel CreateSummary(
        IReadOnlyList<Row> representativeRows,
        string paneKey,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var familyQuests = familyPlan.QuestIds
            .Where(questById.ContainsKey)
            .Select(id => questById[id])
            .ToList();
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(familyPlan.SummaryQuestId, questById, dependentsByQuestId, globalLocaleValue);

        return Create(
            objectiveRows: representativeRows,
            paneKey: paneKey,
            questId: familyPlan.SummaryQuestId,
            objectives: objectives,
            questById: questById,
            failRuleQuests: familyQuests,
            rewardSets: familyQuests.Select(q => q.Rewards).ToList(),
            statusQuestIds: familyPlan.QuestIds,
            labels: labels,
            isSpecialItemTpl: isSpecialItemTpl,
            globalLocaleValue: globalLocaleValue,
            supplementalRewards: dependentUnlockRewards,
            supplementalHeading: SummarySupplementalHeading,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);
    }

    internal static QuestBoardQuestDetailModel CreateConcrete(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var quest = objectiveRows[0].Quest;
        var questId = quest.QuestId ?? string.Empty;
        var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);

        return Create(
            objectiveRows: objectiveRows,
            paneKey: paneKey,
            questId: questId,
            objectives: objectives,
            questById: questById,
            failRuleQuests: new[] { quest },
            rewardSets: new[] { quest.Rewards },
            statusQuestIds: new[] { questId },
            labels: labels,
            isSpecialItemTpl: isSpecialItemTpl,
            globalLocaleValue: globalLocaleValue,
            supplementalRewards: dependentUnlockRewards,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardQuestDetailModel Create(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        string questId,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyList<QuestBranchDto> failRuleQuests,
        IReadOnlyList<IReadOnlyList<QuestRewardDto>> rewardSets,
        IReadOnlyList<string> statusQuestIds,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue,
        IReadOnlyList<QuestRewardDisplayModel>? supplementalRewards = null,
        string? supplementalHeading = null,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;

        return QuestBoardViewModelShared.BuildQuestDetail(
            paneKey: paneKey,
            questId: questId,
            title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
            traderName: first.Trader.Name ?? UnknownTraderName,
            minLevel: quest.MinLevel,
            isEventQuest: quest.Event is not null,
            startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
            prerequisites: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
            failRuleGroups: QuestBoardViewModelShared.BuildFailRuleGroups(failRuleQuests, questById, globalLocaleValue),
            startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
            objectives: objectives,
            objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
            rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(rewardSets, isSpecialItemTpl, supplementalRewards, supplementalHeading),
            statusQuestIds: statusQuestIds,
            btrVariantFamilyKey: btrVariantFamilyKey,
            isBtrVariantFamilySummary: isBtrVariantFamilySummary,
            isBtrVariantFamilyMember: isBtrVariantFamilyMember,
            isModded: quest.IsModded);
    }
}
