using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal enum QuestRewardPresentationKind
{
    Other,
    Item,
    SpecialItem,
    Achievement,
    CurrencyRoubles,
    CurrencyDollars,
    CurrencyEuros,
    SkillExperience,
    TraderStandingPositive,
    TraderStandingNegative,
    Unlock,
    Service
}

internal sealed record QuestPaneSectionLabelsModel(
    string Prerequisites,
    string Unlocks,
    string FailConditions,
    string InitialEquipment,
    string Rewards,
    string ProgressSummaryTemplate);

internal sealed record QuestBoardObjectiveInfoModel(
    string MapName,
    string? QuestType,
    string Text);

internal sealed record QuestBoardQuestObjectiveLineModel(
    string ObjectiveId,
    string ConditionId,
    string ObjectiveNumber,
    MapRefDto? Map,
    string Text,
    bool IsOptional,
    bool IsOffMap,
    bool ShowDividerAfter);

internal sealed record QuestRewardDisplayModel(
    QuestRewardPresentationKind Kind,
    string BadgeText,
    string Amount,
    string Label);

internal sealed record QuestRewardDisplayGroupModel(
    string? Heading,
    IReadOnlyList<QuestRewardDisplayModel> Rewards);

internal sealed record QuestBoardQuestDetailModel(
    string PaneKey,
    string QuestId,
    string Title,
    string TraderName,
    int? MinLevel,
    bool IsEventQuest,
    string? StartDelay,
    IReadOnlyList<string> PrerequisiteLabels,
    IReadOnlyList<string> UnlockLabels,
    IReadOnlyList<QuestBoardObjectiveInfoModel> FailConditions,
    IReadOnlyList<QuestRewardDisplayModel> StartingItems,
    IReadOnlyList<QuestBoardQuestObjectiveLineModel> Objectives,
    string ObjectiveProgressSummary,
    IReadOnlyList<QuestRewardDisplayGroupModel> RewardGroups,
    IReadOnlyList<string> StatusQuestIds,
    string? BtrVariantFamilyKey = null,
    bool IsBtrVariantFamilySummary = false,
    bool IsBtrVariantFamilyMember = false);
