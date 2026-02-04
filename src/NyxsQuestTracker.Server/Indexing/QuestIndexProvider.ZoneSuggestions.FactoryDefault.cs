using System;
using System.Collections.Generic;
using System.Linq;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    // Locale special-case:
    // - "Factory (Night)" (explicit) -> return night candidates
    // - "Factory" (implicit) -> return only day candidates (default)
    // Strict: exact phrase match with the same boundary rules used elsewhere.
    private static bool TryMatchFactoryDefault(
        string text,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex,
        out IReadOnlyList<string>? matchedMapIds)
    {
        matchedMapIds = null;

        if (string.IsNullOrWhiteSpace(text) || prettyNameCandidatesIndex.Count == 0)
            return false;

        // 1) Explicit night form takes precedence.
        if (TryMatchKey(text, "Factory (Night)", prettyNameCandidatesIndex, out var nightIds))
        {
            matchedMapIds = FilterIds(nightIds, includeToken: "night");
            return matchedMapIds.Count > 0;
        }

        // 2) Base name implies day.
        if (TryMatchKey(text, "Factory", prettyNameCandidatesIndex, out var baseIds))
        {
            // Prefer day variant if present.
            var dayOnly = FilterIds(baseIds, includeToken: "day");
            matchedMapIds = dayOnly.Count > 0 ? dayOnly : baseIds;
            return matchedMapIds.Count > 0;
        }

        return false;
    }

    private static bool TryMatchKey(
        string text,
        string key,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex,
        out IReadOnlyList<string> ids)
    {
        ids = Array.Empty<string>();

        if (!prettyNameCandidatesIndex.TryGetValue(key, out var candidateIds) || candidateIds.Count == 0)
            return false;

        var idx = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;

        var beforeOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
        var afterPos = idx + key.Length;
        var afterOk = afterPos >= text.Length || !char.IsLetterOrDigit(text[afterPos]);

        if (!beforeOk || !afterOk)
            return false;

        // Deterministic: distinct + sorted.
        var list = candidateIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        ids = list;
        return true;
    }

    private static IReadOnlyList<string> FilterIds(IReadOnlyList<string> ids, string includeToken)
    {
        var filtered = ids
            .Where(id => id.Contains(includeToken, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        filtered.Sort(StringComparer.OrdinalIgnoreCase);
        return filtered;
    }
}
