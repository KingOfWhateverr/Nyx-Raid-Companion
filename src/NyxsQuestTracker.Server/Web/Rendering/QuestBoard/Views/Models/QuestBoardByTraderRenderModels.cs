using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardByTraderRenderModel(
    QuestPaneSectionLabelsModel SectionLabels,
    IReadOnlyList<QuestBoardByTraderSectionModel> Sections,
    IReadOnlyList<QuestBoardQuestDetailModel> Details);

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
    IReadOnlyList<string> ObjectiveIds,
    IReadOnlyList<string> StatusQuestIds,
    string? BtrVariantFamilyKey = null,
    bool IsBtrVariantFamilySummary = false,
    bool IsBtrVariantFamilyMember = false,
    bool IsModded = false);
