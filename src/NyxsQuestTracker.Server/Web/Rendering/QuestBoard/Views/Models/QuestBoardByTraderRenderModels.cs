using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardByTraderRenderModel(
    IReadOnlyList<QuestBoardByTraderSectionModel> Sections,
    IReadOnlyList<QuestBoardByTraderDetailModel> Details);

internal sealed record QuestBoardByTraderSectionModel(
    string SectionKey,
    string SectionLabel,
    IReadOnlyList<QuestBoardByTraderQuestListItemModel> Quests);

internal sealed record QuestBoardByTraderQuestListItemModel(
    string PaneKey,
    string QuestId,
    string Title,
    string TraderName,
    string MapLabel,
    string? Side,
    int? MinLevel,
    bool IsEventQuest,
    IReadOnlyList<string> ObjectiveIds);

internal sealed record QuestBoardByTraderDetailModel(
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
    IReadOnlyList<QuestBoardObjectiveLineModel> Objectives,
    IReadOnlyList<QuestRewardDisplayModel> Rewards);

internal sealed record QuestBoardObjectiveInfoModel(
    string MapName,
    string? QuestType,
    string Text);

internal sealed record QuestBoardObjectiveLineModel(
    string ObjectiveId,
    string ConditionId,
    string ObjectiveNumber,
    MapRefDto? Map,
    string Text,
    bool IsOptional);

internal sealed record QuestRewardDisplayModel(
    string Amount,
    string Label);
