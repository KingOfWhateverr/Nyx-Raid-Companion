using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Maps;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    private static bool IsConcreteMapId(string? mapId, MapCatalog? catalog)
    {
        if (string.IsNullOrWhiteSpace(mapId))
            return false;

        if (catalog is null)
            return false;

        var id = mapId.Trim();

        // Exclude synthetic UI map buckets.
        if (string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return catalog.MapsById.ContainsKey(id);
    }

    /// <summary>
    /// Try to match exactly one unique map pretty-name token inside <paramref name="text"/>.
    /// Returns the corresponding canonical mapId when unambiguous; otherwise returns null.
    /// </summary>
    private static string? TryMatchUniquePrettyNameInText(
        string text,
        IReadOnlyDictionary<string, string> prettyNameIndex)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (prettyNameIndex.Count == 0)
            return null;

        var haystack = text.AsSpan();
        var haystackLower = text.ToLowerInvariant();

        string? matchedMapId = null;

        foreach (var kvp in prettyNameIndex)
        {
            var needleLower = kvp.Key;
            if (needleLower.Length == 0)
                continue;

            var idx = haystackLower.IndexOf(needleLower, StringComparison.Ordinal);
            if (idx < 0)
                continue;

            // Basic token boundary checks: do not match inside other words/digits.
            var start = idx;
            var end = idx + needleLower.Length;

            bool leftOk = start == 0 || !char.IsLetterOrDigit(haystack[start - 1]);
            bool rightOk = end >= haystack.Length || !char.IsLetterOrDigit(haystack[end]);

            if (!leftOk || !rightOk)
                continue;

            var mapId = kvp.Value;
            if (string.IsNullOrWhiteSpace(mapId))
                continue;

            if (matchedMapId is null)
            {
                matchedMapId = mapId;
                continue;
            }

            // Multiple different map hits in the same text -> ambiguous.
            if (!string.Equals(matchedMapId, mapId, StringComparison.Ordinal))
                return null;
        }

        return matchedMapId;
    }
}
