using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestPrerequisiteDisplayBuilder
{
    internal static IReadOnlyList<string> ResolvePrerequisiteLabels(
        QuestBranchDto quest,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        if (quest.StartRequirements is null || quest.StartRequirements.Count == 0)
        {
            return QuestDisplayNameFormatter.ResolveQuestLabels(quest.PrerequisiteQuestIds, questById, globalLocaleValue);
        }

        var labels = new List<string>();
        foreach (var requirement in quest.StartRequirements)
        {
            if (requirement is null || string.IsNullOrWhiteSpace(requirement.Kind))
            {
                continue;
            }

            if (requirement.Kind.Equals("Level", StringComparison.OrdinalIgnoreCase)
                && requirement.Value.HasValue)
            {
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add(compareMethod == ">="
                    ? $"Level {FormatRequirementNumber(requirement.Value.Value)}"
                    : $"Level {compareMethod} {FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(requirement.QuestId) || !questById.TryGetValue(requirement.QuestId, out var prerequisiteQuest))
                {
                    continue;
                }

                labels.Add(QuestDisplayNameFormatter.ResolveQuestDisplayName(
                    requirement.QuestId,
                    prerequisiteQuest.Title ?? prerequisiteQuest.QuestName,
                    globalLocaleValue));
                continue;
            }

            if (requirement.Kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = QuestDisplayNameFormatter.ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                labels.Add($"{traderName} LL{FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = QuestDisplayNameFormatter.ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add($"{traderName} rep {compareMethod} {requirement.Value.Value.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        return labels
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string NormalizeCompareMethod(string? compareMethod)
        => string.IsNullOrWhiteSpace(compareMethod) ? ">=" : compareMethod.Trim();

    private static string FormatRequirementNumber(double value)
    {
        var rounded = Math.Round(value);
        if (Math.Abs(value - rounded) < 0.000001d)
        {
            return rounded.ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
