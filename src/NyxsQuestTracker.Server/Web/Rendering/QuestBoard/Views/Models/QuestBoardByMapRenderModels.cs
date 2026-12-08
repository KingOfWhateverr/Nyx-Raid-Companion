using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardByMapRenderModel(
    QuestPaneSectionLabelsModel SectionLabels,
    IReadOnlyList<QuestBoardByMapSectionModel> Sections,
    IReadOnlyList<QuestBoardQuestDetailModel> Details,
    QuestBoardMapRaidPrepModel? RaidPrep = null);

internal sealed record QuestBoardMapRaidPrepModel(
    string MapId,
    string MapLabel,
    int QuestCount,
    IReadOnlyList<QuestBoardMapRaidPrepItemModel> BringOrPlantItems,
    IReadOnlyList<QuestBoardMapRaidPrepItemModel> FindOrHandoverItems,
    IReadOnlyList<QuestBoardMapRaidPrepConstraintModel> SpecialConstraints);

internal sealed record QuestBoardMapRaidPrepItemModel(
    string Label,
    int TotalCount,
    bool FoundInRaidOnly,
    bool IsQuestItem,
    IReadOnlyList<string> QuestIds,
    IReadOnlyList<string> QuestTitles);

internal sealed record QuestBoardMapRaidPrepConstraintModel(
    string Kind,
    string Summary,
    IReadOnlyList<string> QuestIds,
    IReadOnlyList<string> QuestTitles);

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
    bool IsBtrVariantFamilyMember = false,
    bool IsModded = false);
