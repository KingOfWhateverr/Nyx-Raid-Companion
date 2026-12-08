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
    Experience,
    SkillExperience,
    TraderStandingPositive,
    TraderStandingNegative,
    Unlock,
    QuestUnlock,
    TraderUnlock,
    Service
}

internal sealed record QuestPaneSectionLabelsModel(
    string Prerequisites,
    string FailConditions,
    string InitialEquipment,
    string Rewards,
    string ProgressSummaryTemplate);

internal sealed record QuestBoardFailRuleModel(
    string TriggerBadge,
    string EffectBadge,
    string PrimaryText,
    string? MetaText,
    string? RelatedQuestId = null,
    string? RelatedQuestLabel = null);

internal sealed record QuestReferenceDisplayModel(
    string Label,
    string? QuestId = null);

internal sealed record QuestBoardFailRuleGroupModel(
    IReadOnlyList<QuestBoardFailRuleModel> Rules);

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
    string Label,
    string? RelatedQuestId = null);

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
    IReadOnlyList<QuestReferenceDisplayModel> Prerequisites,
    IReadOnlyList<QuestBoardFailRuleGroupModel> FailRuleGroups,
    IReadOnlyList<QuestRewardDisplayModel> StartingItems,
    IReadOnlyList<QuestBoardQuestObjectiveLineModel> Objectives,
    string ObjectiveProgressSummary,
    IReadOnlyList<QuestRewardDisplayGroupModel> RewardGroups,
    IReadOnlyList<string> StatusQuestIds,
    string? BtrVariantFamilyKey = null,
    bool IsBtrVariantFamilySummary = false,
    bool IsBtrVariantFamilyMember = false,
    bool IsModded = false);
