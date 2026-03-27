using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardByMapRenderModel(
    QuestPaneSectionLabelsModel SectionLabels,
    IReadOnlyList<QuestBoardByMapSectionModel> Sections,
    IReadOnlyList<QuestBoardByMapDetailModel> Details);

internal sealed record QuestBoardByMapSectionModel(
    string SectionKey,
    string SectionLabel,
    IReadOnlyList<QuestBoardByMapQuestListItemModel> Quests);

internal sealed record QuestBoardByMapQuestListItemModel(
    string PaneKey,
    string QuestId,
    string Title,
    string TraderName,
    string SectionLabel,
    string? Side,
    int? MinLevel,
    bool IsEventQuest,
    IReadOnlyList<string> ObjectiveIds);

internal sealed record QuestBoardByMapDetailModel(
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
    IReadOnlyList<QuestBoardByMapObjectiveLineModel> Objectives,
    string ObjectiveProgressSummary,
    IReadOnlyList<QuestRewardDisplayModel> Rewards);

internal sealed record QuestBoardByMapObjectiveLineModel(
    string ObjectiveId,
    string ConditionId,
    string ObjectiveNumber,
    MapRefDto? Map,
    string Text,
    bool IsOptional,
    bool IsOffMap,
    bool ShowDividerAfter);
