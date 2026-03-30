using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed record QuestBoardBtrVariantFamilyPlan(
    string FamilyKey,
    string SummaryPaneKey,
    string SummaryQuestId,
    IReadOnlyList<string> QuestIds);

internal static class QuestBoardBtrVariantFamilySupport
{
    internal static Dictionary<string, QuestBoardBtrVariantFamilyPlan> BuildPlans(
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId)
    {
        var plansByQuestId = new Dictionary<string, QuestBoardBtrVariantFamilyPlan>(StringComparer.OrdinalIgnoreCase);

        var families = questRowsByQuestId.Values
            .Where(rows => rows.Count > 0)
            .Select(rows => rows[0].Quest)
            .Where(QuestBoardViewModelShared.CanCollapseBtrVariantFamily)
            .GroupBy(q => q.QuestName, StringComparer.Ordinal)
            .Where(g => g.Count() > 1);

        foreach (var family in families)
        {
            var orderedQuestIds = family
                .Select(q => q.QuestId)
                .Where(id => !string.IsNullOrWhiteSpace(id) && questRowsByQuestId.ContainsKey(id))
                .OrderBy(id => questRowsByQuestId[id][0].Order)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (orderedQuestIds.Count <= 1)
            {
                continue;
            }

            var familyKey = string.Concat("btr-family::", family.Key);
            var summaryQuestId = orderedQuestIds[0];
            var plan = new QuestBoardBtrVariantFamilyPlan(
                FamilyKey: familyKey,
                SummaryPaneKey: familyKey,
                SummaryQuestId: summaryQuestId,
                QuestIds: orderedQuestIds);

            foreach (var questId in orderedQuestIds)
            {
                plansByQuestId[questId] = plan;
            }
        }

        return plansByQuestId;
    }

    internal static IReadOnlyList<Row> GetRepresentativeRows(
        QuestBoardBtrVariantFamilyPlan plan,
        IReadOnlyDictionary<string, List<Row>> questRowsByQuestId)
        => questRowsByQuestId.TryGetValue(plan.SummaryQuestId, out var rows)
            ? rows
            : Array.Empty<Row>();

    internal static IEnumerable<QuestConditionNodeDto> GetDistinctFailConditions(
        IEnumerable<QuestConditionNodeDto> failConditions)
        => failConditions
            .GroupBy(c => string.Concat(
                QuestBoardViewModelShared.NormalizeQuestTextKey(c.ConditionText),
                "|",
                c.QuestType ?? string.Empty,
                "|",
                c.Map?.Id ?? string.Empty,
                "|",
                c.Map?.Name ?? string.Empty), StringComparer.Ordinal)
            .Select(g => g.First());
}
