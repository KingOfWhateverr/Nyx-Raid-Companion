using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed record QuestBoardQuestListItemData(
    string PaneKey,
    string QuestId,
    string Title,
    string TraderName,
    string ContextLabel,
    string? Side,
    int? MinLevel,
    bool IsEventQuest,
    IReadOnlyList<string> ObjectiveIds,
    IReadOnlyList<string> StatusQuestIds,
    string? BtrVariantFamilyKey = null,
    bool IsBtrVariantFamilySummary = false,
    bool IsBtrVariantFamilyMember = false,
    bool IsModded = false);

internal static class QuestBoardQuestListItemFactory
{
    private const string UnknownTraderName = "(Unknown trader)";

    internal static QuestBoardQuestListItemData CreateNormal(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        string contextLabel,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;
        var questId = quest.QuestId ?? string.Empty;

        return Create(
            objectiveRows: objectiveRows,
            paneKey: paneKey,
            questId: questId,
            contextLabel: contextLabel,
            statusQuestIds: new[] { questId },
            globalLocaleValue: globalLocaleValue);
    }

    internal static QuestBoardQuestListItemData CreateSummary(
        IReadOnlyList<Row> representativeRows,
        string paneKey,
        string contextLabel,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        Func<string, string?> globalLocaleValue)
        => Create(
            objectiveRows: representativeRows,
            paneKey: paneKey,
            questId: familyPlan.SummaryQuestId,
            contextLabel: contextLabel,
            statusQuestIds: familyPlan.QuestIds,
            globalLocaleValue: globalLocaleValue,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilySummary: true);

    internal static QuestBoardQuestListItemData CreateConcrete(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        string contextLabel,
        QuestBoardBtrVariantFamilyPlan familyPlan,
        Func<string, string?> globalLocaleValue)
    {
        var first = objectiveRows[0];
        var questId = first.Quest.QuestId ?? string.Empty;

        return Create(
            objectiveRows: objectiveRows,
            paneKey: paneKey,
            questId: questId,
            contextLabel: contextLabel,
            statusQuestIds: new[] { questId },
            globalLocaleValue: globalLocaleValue,
            btrVariantFamilyKey: familyPlan.FamilyKey,
            isBtrVariantFamilyMember: true);
    }

    private static QuestBoardQuestListItemData Create(
        IReadOnlyList<Row> objectiveRows,
        string paneKey,
        string questId,
        string contextLabel,
        IReadOnlyList<string> statusQuestIds,
        Func<string, string?> globalLocaleValue,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
    {
        var first = objectiveRows[0];
        var quest = first.Quest;

        return new QuestBoardQuestListItemData(
            PaneKey: paneKey,
            QuestId: questId,
            Title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue),
            TraderName: first.Trader.Name ?? UnknownTraderName,
            ContextLabel: contextLabel,
            Side: quest.RequiredSide,
            MinLevel: quest.MinLevel,
            IsEventQuest: quest.Event is not null,
            ObjectiveIds: objectiveRows.Select(r => r.Objective.ObjectiveId ?? string.Empty).ToList(),
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember,
            IsModded: quest.IsModded);
    }
}
