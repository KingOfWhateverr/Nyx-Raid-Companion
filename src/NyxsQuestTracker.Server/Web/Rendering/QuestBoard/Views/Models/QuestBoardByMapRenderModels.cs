using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardByMapRenderModel(
    QuestPaneSectionLabelsModel SectionLabels,
    IReadOnlyList<QuestBoardByMapSectionModel> Sections,
    IReadOnlyList<QuestBoardQuestDetailModel> Details);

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
    IReadOnlyList<string> ObjectiveIds,
    IReadOnlyList<string> StatusQuestIds,
    string? BtrVariantFamilyKey = null,
    bool IsBtrVariantFamilySummary = false,
    bool IsBtrVariantFamilyMember = false);
