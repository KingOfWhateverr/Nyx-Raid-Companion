using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestLocationLabelFormatter
{
    internal static string ResolveObjectiveMapName(MapRefDto? map)
    {
        if (map is null)
        {
            return "No Location";
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var names = map.Names is not null && map.Names.Count == map.Ids.Count
                ? map.Names
                : map.Ids;
            return string.Join("\n", names.Where(n => !string.IsNullOrWhiteSpace(n)));
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            return map.Name!;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return map.Id!;
        }

        return "No Location";
    }

    internal static string BuildFailRuleMapQualifier(QuestBranchDto quest, QuestFailRuleDto rule)
    {
        var labels = new List<string>();

        if (rule.LocationIds is { Count: > 0 })
        {
            labels.AddRange(rule.LocationIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => MapDisplayNameResolver.TryGetDisplayName(id) ?? id));
        }
        else if (rule.ZoneIds is { Count: > 0 } || string.Equals(rule.TriggerKind, "Plant", StringComparison.OrdinalIgnoreCase))
        {
            labels.AddRange(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions)
                .Where(node => string.Equals(node.RootConditionId, rule.RootConditionId, StringComparison.OrdinalIgnoreCase))
                .SelectMany(node => EnumerateFailRuleMapLabels(node.Map)));
        }

        labels = labels
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(label => !string.IsNullOrWhiteSpace(label)
                && !string.Equals(label, "Any", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "Any Location", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "No Location", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(label, "Unresolved", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return labels.Count switch
        {
            0 => string.Empty,
            1 => $" on {labels[0]}",
            2 => $" on {labels[0]} or {labels[1]}",
            _ => " on a required map",
        };
    }

    internal static string? ResolveZoneDisplayText(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return null;
        }

        return zoneId.Trim() switch
        {
            "Wrong_wheels" => "the wrong wheels",
            _ => HumanizeZoneToken(zoneId),
        };
    }

    private static IEnumerable<string> EnumerateFailRuleMapLabels(MapRefDto? map)
    {
        if (map is null)
        {
            yield break;
        }

        if (map.Names is { Count: > 0 })
        {
            foreach (var name in map.Names)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    yield return name;
                }
            }

            yield break;
        }

        if (map.Ids is { Count: > 0 })
        {
            foreach (var id in map.Ids)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    yield return MapDisplayNameResolver.TryGetDisplayName(id) ?? id;
                }
            }

            yield break;
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            yield return map.Name!;
            yield break;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            yield return MapDisplayNameResolver.TryGetDisplayName(map.Id) ?? map.Id!;
        }
    }

    private static string HumanizeZoneToken(string rawZoneId)
    {
        var token = rawZoneId.Trim().Replace('_', ' ').Replace('-', ' ');
        token = QuestIndexBuilder.SplitCamelCaseToken(token);
        while (token.Contains("  ", StringComparison.Ordinal))
        {
            token = token.Replace("  ", " ", StringComparison.Ordinal);
        }

        return token.Trim();
    }
}
