using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Maps;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    // We treat these synthetic IDs as non-concrete for zone->map suggestions.
    private static bool IsConcreteMapId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
            return false;

        return !mapId.Equals(MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.SellId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase);
    }


    private static string? ToLogicalMapId(string? concreteMapId)
    {
        if (string.IsNullOrWhiteSpace(concreteMapId))
        {
            return null;
        }

        // Collapse Ground Zero variants to a single logical id.
        if (concreteMapId.Equals("sandbox_high", StringComparison.OrdinalIgnoreCase))
        {
            return "sandbox";
        }

        return concreteMapId;
    }

    private static bool TryMatchPrettyNameCandidatesInText(
        string? text,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex,
        out IReadOnlyList<string>? matchedMapIds)
    {
        matchedMapIds = null;

        if (string.IsNullOrWhiteSpace(text) || prettyNameCandidatesIndex.Count == 0)
            return false;

        // Normalize whitespace to avoid false negatives on locale strings that may contain
        // non-breaking spaces or other unicode whitespace.
        // This remains strict phrase matching after normalization (no fuzzy heuristics).
        var hay = NormalizeForStrictMatch(text);

        // Ground Zero rule: only match the base phrase "Ground Zero" and always collapse to the
        // single logical map id "sandbox" (we do not attempt to infer Low/High from locale text).
        if (TryMatchExactPhraseBounded(hay, "Ground Zero"))
        {
            matchedMapIds = new[] { "sandbox" };
            return true;
        }

        // Factory default rule: "Factory" implies day unless text explicitly indicates night.
        // This remains strict: exact phrase match + boundary checks.
        if (TryMatchFactoryDefault(hay, prettyNameCandidatesIndex, out matchedMapIds))
        {
            return true;
        }

        // Strict: exact pretty-name match with basic boundary checks (no fuzzy matching).
        // We match case-insensitively and require the pretty name not be adjacent to a letter/digit.
        // Deterministic tie-break: prefer longer names first, then ordinal by name.
        foreach (var kvp in prettyNameCandidatesIndex
                     .OrderByDescending(k => k.Key.Length)
                     .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var pretty = NormalizeForStrictMatch(kvp.Key);
            var mapIds = kvp.Value;

            if (pretty.Length == 0 || mapIds.Count == 0)
                continue;

            var idx = CultureInvariantIndexOf(hay, pretty);
            if (idx < 0)
                continue;

            // boundary checks against original string
            var beforeOk = idx == 0 || !char.IsLetterOrDigit(hay[idx - 1]);
            var afterPos = idx + pretty.Length;
            var afterOk = afterPos >= hay.Length || !char.IsLetterOrDigit(hay[afterPos]);

            if (!beforeOk || !afterOk)
                continue;

            matchedMapIds = mapIds;
            return true;
        }

        return false;
    }

    private static bool TryMatchExactPhraseBounded(string hay, string phrase)
    {
        if (string.IsNullOrWhiteSpace(hay) || string.IsNullOrWhiteSpace(phrase))
            return false;

        var start = 0;
        while (true)
        {
            var idx = hay.IndexOf(phrase, start, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return false;

            var beforeOk = idx == 0 || !char.IsLetterOrDigit(hay[idx - 1]);
            var afterPos = idx + phrase.Length;
            var afterOk = afterPos >= hay.Length || !char.IsLetterOrDigit(hay[afterPos]);

            if (beforeOk && afterOk)
                return true;

            start = idx + 1;
            if (start >= hay.Length)
                return false;
        }
    }


    private static string NormalizeForStrictMatch(string value)
    {
        // Convert any whitespace to a single ASCII space and collapse repeats.
        // Keep all other characters as-is.
        var s = value.Trim();
        if (s.Length == 0)
        {
            return string.Empty;
        }

        var chars = new List<char>(s.Length);
        var lastWasSpace = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    chars.Add(' ');
                    lastWasSpace = true;
                }
                continue;
            }

            chars.Add(ch);
            lastWasSpace = false;
        }

        // Trim again in case we collapsed to leading/trailing spaces.
        return new string(chars.ToArray()).Trim();
    }

    private static int CultureInvariantIndexOf(string hay, string needleLower)
    {
        // needleLower is expected lower-cased already.
        // Use OrdinalIgnoreCase search to avoid culture variance.
        return hay.IndexOf(needleLower, StringComparison.OrdinalIgnoreCase);
    }

    private void ObserveQuestZonesWithSuggestions(
        string questId,
        QuestIndexObjectiveDto objective,
        IReadOnlyList<QuestIndexObjectiveLeafDto> leaves,
        MapCatalog? mapCatalog,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex)
    {
        // Runtime quest-zone suggestion mutation is intentionally disabled.
        // quest-zones.json is treated as static runtime input.
    }

}
