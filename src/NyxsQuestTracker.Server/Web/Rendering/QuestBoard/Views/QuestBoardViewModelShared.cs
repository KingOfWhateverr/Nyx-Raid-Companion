using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardViewModelShared
{
    internal static Dictionary<string, QuestBranchDto> BuildQuestById(IEnumerable<Row> rows)
        => rows
            .Where(r => r.Quest?.QuestId is not null)
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.First().Quest)
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, List<string>> BuildDependentsByQuestId(
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in questById.Keys)
        {
            dependentsByQuestId[id] = new List<string>();
        }

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrerequisiteQuestIds ?? Array.Empty<string>())
            {
                if (!questById.ContainsKey(prerequisiteId))
                {
                    continue;
                }

                dependentsByQuestId[prerequisiteId].Add(quest.QuestId);
            }
        }

        return dependentsByQuestId;
    }

    internal static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;

            if (node.Children is null || node.Children.Count == 0)
            {
                continue;
            }

            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(node.Children[i]);
            }
        }
    }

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

    internal static string? TryExtractTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return null;
        }

        var suffix = label[(markerIndex + 5)..].Trim();
        return suffix.Length == 0 ? null : suffix;
    }

    internal static string RemoveTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return string.Empty;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return label;
        }

        return label[..(markerIndex + 4)].TrimEnd();
    }

    internal static string TraderCssSlug(string? traderName)
    {
        if (string.IsNullOrWhiteSpace(traderName))
        {
            return "unknown";
        }

        var name = traderName.Trim();
        var builder = new StringBuilder(name.Length);
        var lastDash = false;

        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
                lastDash = false;
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                builder.Append((char)(ch + 32));
                lastDash = false;
                continue;
            }

            if (ch == ' ' || ch == '_' || ch == '-')
            {
                if (!lastDash && builder.Length > 0)
                {
                    builder.Append('-');
                    lastDash = true;
                }
            }
        }

        var slug = builder.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "unknown" : slug;
    }

    internal static string Trunc(string value, int max)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= max)
        {
            return value;
        }

        return value[..(max - 3)] + "...";
    }

    internal static string JsString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': builder.Append("\\\\"); break;
                case '\'': builder.Append("\\'"); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                case '<': builder.Append("\\x3C"); break;
                case '>': builder.Append("\\x3E"); break;
                default:
                    if (ch < 32)
                    {
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    internal static string FormatRewardAmount(decimal? amount)
        => amount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
}
