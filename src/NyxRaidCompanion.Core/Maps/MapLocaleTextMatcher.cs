using System;
using System.Text.RegularExpressions;

namespace NyxRaidCompanion.Core.Maps;

/// <summary>
/// Matches unambiguous single-map English references in objective prose using word boundaries
/// and exclusion guards (for example "(excluding Factory)").
/// </summary>
public static class MapLocaleTextMatcher
{
    private static readonly (string CanonicalId, Regex Pattern)[] s_localeMatchers =
    {
        ("bigmap", CreateCapitalizedMapRegex("Customs")),
        ("factory4_day", CreateCapitalizedMapRegex("Factory")),
        ("woods", CreateCapitalizedMapRegex("Woods")),
        ("interchange", CreateCapitalizedMapRegex("Interchange")),
        ("shoreline", CreateCapitalizedMapRegex("Shoreline")),
        ("rezervbase", CreateCapitalizedMapRegex("Reserve")),
        ("lighthouse", CreateCapitalizedMapRegex("Lighthouse")),
        ("tarkovstreets", CreateIgnoreCaseMapRegex(@"Streets\s+of\s+Tarkov")),
        ("sandbox", CreateIgnoreCaseMapRegex(@"Ground\s+Zero")),
        ("laboratory", new Regex(@"\b(?:The\s+Lab|Lab)\b", RegexOptions.Compiled)),
        ("labyrinth", new Regex(@"\b(?:The\s+)?Labyrinth\b", RegexOptions.Compiled)),
        ("terminal", CreateCapitalizedMapRegex("Terminal")),
        ("icebreaker", new Regex(@"\b(?:[Tt]he\s+icebreaker|Icebreaker)\b", RegexOptions.Compiled)),
    };

    private static readonly Regex s_exclusionPrefixRegex =
        new(@"\b(?:excluding|except)\s+(?:[^,.;:()]*\s+)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool TryMatchSingleCanonicalMap(string? objectiveText, out string canonicalMapId)
    {
        canonicalMapId = string.Empty;
        if (string.IsNullOrWhiteSpace(objectiveText))
        {
            return false;
        }

        var text = objectiveText.Trim();
        if (text.Contains("any location", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? matched = null;

        foreach (var (candidateMapId, regex) in s_localeMatchers)
        {
            var matches = regex.Matches(text);
            if (matches.Count == 0)
            {
                continue;
            }

            var hasPositiveMatch = false;
            foreach (Match match in matches)
            {
                var windowStart = Math.Max(0, match.Index - 32);
                var prefix = text.Substring(windowStart, match.Index - windowStart);
                if (!s_exclusionPrefixRegex.IsMatch(prefix))
                {
                    hasPositiveMatch = true;
                    break;
                }
            }

            if (!hasPositiveMatch)
            {
                continue;
            }

            if (matched is null)
            {
                matched = candidateMapId;
                continue;
            }

            if (!string.Equals(matched, candidateMapId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(matched))
        {
            return false;
        }

        canonicalMapId = matched;
        return true;
    }

    private static Regex CreateCapitalizedMapRegex(string mapName)
        => new($@"\b{Regex.Escape(mapName)}\b", RegexOptions.Compiled);

    private static Regex CreateIgnoreCaseMapRegex(string pattern)
        => new($@"\b{pattern}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
}
