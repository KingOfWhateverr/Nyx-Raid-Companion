using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByTraderViewModelBuilder
{
    internal QuestBoardByTraderRenderModel Build(
        IReadOnlyList<Row> rows,
        Func<string, string> mapDisplayName,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var orderedRows = rows.OrderBy(r => r.Order).ToList();
        var questById = QuestBoardViewModelShared.BuildQuestById(orderedRows);
        var dependentsByQuestId = QuestBoardViewModelShared.BuildDependentsByQuestId(questById);
        var questRowsByQuestId = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Order).ToList(), StringComparer.OrdinalIgnoreCase);
        var questRows = questRowsByQuestId.Values
            .OrderBy(g => g[0].Order)
            .ToList();
        var btrFamilyPlansByQuestId = QuestBoardBtrVariantFamilySupport.BuildPlans(questRowsByQuestId);

        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var sections = new List<QuestBoardByTraderSectionModel>();
        var details = new List<QuestBoardQuestDetailModel>();
        string? activeSectionKey = null;
        var activeSectionLabel = string.Empty;
        var currentQuests = new List<QuestBoardByTraderQuestListItemModel>();
        var emittedFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var objectiveRows in questRows)
        {
            var first = objectiveRows[0];
            var questId = first.Quest.QuestId ?? string.Empty;
            var traderName = first.Trader.Name ?? "(Unknown trader)";
            var sectionKey = first.Trader.TraderId ?? string.Empty;

            if (!string.Equals(activeSectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                FlushSection(sections, ref activeSectionKey, ref activeSectionLabel, ref currentQuests);
                activeSectionKey = sectionKey;
                activeSectionLabel = traderName;
                currentQuests = new List<QuestBoardByTraderQuestListItemModel>();
            }

            if (btrFamilyPlansByQuestId.TryGetValue(questId, out var familyPlan))
            {
                if (!emittedFamilies.Add(familyPlan.FamilyKey))
                {
                    continue;
                }

                var representativeRows = QuestBoardBtrVariantFamilySupport.GetRepresentativeRows(familyPlan, questRowsByQuestId);
                if (representativeRows.Count == 0)
                {
                    continue;
                }

                currentQuests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateSummary(
                    representativeRows,
                    paneKey: familyPlan.SummaryPaneKey,
                    contextLabel: BuildMapLabel(representativeRows, mapDisplayName),
                    familyPlan,
                    globalLocaleValue)));
                details.Add(QuestBoardQuestDetailFactory.CreateSummary(
                    representativeRows,
                    paneKey: familyPlan.SummaryPaneKey,
                    objectives: QuestBoardObjectiveLineFactory.CreateFromRows(representativeRows),
                    familyPlan,
                    questById,
                    dependentsByQuestId,
                    labels,
                    isSpecialItemTpl,
                    globalLocaleValue));

                foreach (var familyQuestId in familyPlan.QuestIds)
                {
                    if (!questRowsByQuestId.TryGetValue(familyQuestId, out var familyRows) || familyRows.Count == 0)
                    {
                        continue;
                    }

                    currentQuests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateConcrete(
                        familyRows,
                        paneKey: familyQuestId,
                        contextLabel: BuildMapLabel(familyRows, mapDisplayName),
                        familyPlan,
                        globalLocaleValue)));
                    details.Add(QuestBoardQuestDetailFactory.CreateConcrete(
                        familyRows,
                        paneKey: familyQuestId,
                        objectives: QuestBoardObjectiveLineFactory.CreateFromRows(familyRows),
                        familyPlan,
                        questById,
                        dependentsByQuestId,
                        labels,
                        isSpecialItemTpl,
                        globalLocaleValue));
                }

                continue;
            }

            currentQuests.Add(ToQuestListItem(QuestBoardQuestListItemFactory.CreateNormal(
                objectiveRows,
                paneKey: questId,
                contextLabel: BuildMapLabel(objectiveRows, mapDisplayName),
                globalLocaleValue)));
            details.Add(QuestBoardQuestDetailFactory.CreateNormal(
                objectiveRows,
                paneKey: questId,
                objectives: QuestBoardObjectiveLineFactory.CreateFromRows(objectiveRows),
                questById,
                dependentsByQuestId,
                labels,
                isSpecialItemTpl,
                globalLocaleValue));
        }

        FlushSection(sections, ref activeSectionKey, ref activeSectionLabel, ref currentQuests);

        return new QuestBoardByTraderRenderModel(labels, sections, details);
    }

    private static void FlushSection(
        List<QuestBoardByTraderSectionModel> sections,
        ref string? activeSectionKey,
        ref string activeSectionLabel,
        ref List<QuestBoardByTraderQuestListItemModel> currentQuests)
    {
        if (activeSectionKey is null)
        {
            return;
        }

        sections.Add(new QuestBoardByTraderSectionModel(activeSectionKey, activeSectionLabel, currentQuests));
    }

    private static string BuildMapLabel(IReadOnlyList<Row> objectiveRows, Func<string, string> mapDisplayName)
        => QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName);

    private static QuestBoardByTraderQuestListItemModel ToQuestListItem(QuestBoardQuestListItemData item)
        => new(
            PaneKey: item.PaneKey,
            QuestId: item.QuestId,
            Title: item.Title,
            TraderName: item.TraderName,
            MapLabel: item.ContextLabel,
            Side: item.Side,
            MinLevel: item.MinLevel,
            IsEventQuest: item.IsEventQuest,
            ObjectiveIds: item.ObjectiveIds,
            StatusQuestIds: item.StatusQuestIds,
            BtrVariantFamilyKey: item.BtrVariantFamilyKey,
            IsBtrVariantFamilySummary: item.IsBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: item.IsBtrVariantFamilyMember,
            IsModded: item.IsModded);
}
