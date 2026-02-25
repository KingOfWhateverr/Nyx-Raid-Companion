using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Maps;

namespace NyxsQuestTracker.Server.Indexing;

/// <summary>
/// Helper methods used by quest-zone map-suggestion logic.
/// Kept in a separate partial to avoid large diffs in QuestIndexProvider.cs.
/// </summary>
public sealed partial class QuestIndexProvider
{
    private static string? TryGetBasePrettyName(string prettyName)
    {
        if (string.IsNullOrWhiteSpace(prettyName))
        {
            return null;
        }

        var name = prettyName.Trim();
        // Strip known variant suffixes used in display names.
        // This is intentionally small and explicit (no fuzzy rules).
        //
        // IMPORTANT: Some upstream names have no space before the parenthesis (e.g. "Ground Zero(Low)").
        // We support both forms so locale phrase matching can still target the base name (e.g. "Ground Zero").
        var suffixes = new[] { " (Day)", " (Night)", " (Low)", " (High)", "(Day)", "(Night)", "(Low)", "(High)" };
        foreach (var s in suffixes)
        {
            if (name.EndsWith(s, StringComparison.OrdinalIgnoreCase))
            {
                var baseName = name.Substring(0, name.Length - s.Length).Trim();
                return baseName.Length == 0 ? null : baseName;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds a lookup from map pretty-name to one or more concrete map ids.
    /// Unlike <see cref="BuildUniquePrettyNameIndex"/>, this retains ambiguous pretty-names
    /// (e.g. Factory day/night) so the locale-based suggester can emit a bounded set of candidates.
    /// </summary>
    private static IReadOnlyDictionary<string, List<string>> BuildPrettyNameCandidatesIndex(MapCatalog? catalog)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (catalog is null)
        {
            return result;
        }

        void Add(string key, string mapId)
        {
            var k = key.Trim();
            if (k.Length == 0)
            {
                return;
            }

            if (!result.TryGetValue(k, out var list))
            {
                list = new List<string>();
                result[k] = list;
            }

            if (!list.Contains(mapId, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(mapId);
            }
        }

        // 1) Concrete pretty names + base-name variants (suffix-stripped) for day/night/low/high.
        foreach (var map in catalog.MapsById.Values)
        {
            if (string.IsNullOrWhiteSpace(map.Name) || string.IsNullOrWhiteSpace(map.MapId))
            {
                continue;
            }

            var mapId = map.MapId.Trim();
            if (mapId.Length == 0)
            {
                continue;
            }

            var pretty = map.Name.Trim();
            if (pretty.Length == 0)
            {
                continue;
            }

            Add(pretty, mapId);

            var baseKey = TryGetBasePrettyName(pretty);
            if (!string.IsNullOrWhiteSpace(baseKey))
            {
                Add(baseKey!, mapId);
            }
        }

        // 2) Human-facing aliases (filtered): allows matches like "Laboratory" / "Reserve base" if present.
        foreach (var kvp in catalog.AliasToMapId)
        {
            var alias = (kvp.Key ?? string.Empty).Trim();
            var mapId = (kvp.Value ?? string.Empty).Trim();

            if (alias.Length == 0 || mapId.Length == 0)
            {
                continue;
            }

            if (!LooksLikeHumanFacingAlias(alias))
            {
                continue;
            }

            Add(alias, mapId);

            var baseKey = TryGetBasePrettyName(alias);
            if (!string.IsNullOrWhiteSpace(baseKey))
            {
                Add(baseKey!, mapId);
            }
        }

        // 3) Tiny explicit synonyms (strict, deterministic).
        // Resolve the likely canonical ids from the catalog (no guessing beyond these named intents).
        var labId = FindMapIdByNameOrIdHint(catalog, nameContains: "Lab", idContains: "laboratory");
        if (!string.IsNullOrWhiteSpace(labId))
        {
            Add("The Lab", labId!);
            Add("Laboratory", labId!);
            Add("Lab", labId!);
            Add("Labs", labId!);
        }

        var reserveId = FindMapIdByNameOrIdHint(catalog, nameContains: "Reserve", idContains: "rezerv");
        if (!string.IsNullOrWhiteSpace(reserveId))
        {
            Add("Reserve", reserveId!);
            Add("Reserve base", reserveId!);
        }

        return result;
    }

    private static bool LooksLikeHumanFacingAlias(string alias)
    {
        // Keep this intentionally conservative: accept letter/space/hyphen/apostrophe/parentheses.
        // Reject internal-ish keys (underscores, slashes, dots, colons, etc.).
        if (alias.IndexOf('_') >= 0 || alias.IndexOf('/') >= 0 || alias.IndexOf('\\') >= 0 || alias.IndexOf('.') >= 0 || alias.IndexOf(':') >= 0)
        {
            return false;
        }

        bool hasLetter = false;
        foreach (var ch in alias)
        {
            if (char.IsLetter(ch))
            {
                hasLetter = true;
                continue;
            }

            if (char.IsDigit(ch) || ch == ' ' || ch == '-' || ch == '\'' || ch == '(' || ch == ')')
            {
                continue;
            }

            // reject anything else (commas, braces, etc.)
            return false;
        }

        return hasLetter;
    }

    private static string? FindMapIdByNameOrIdHint(MapCatalog catalog, string nameContains, string idContains)
    {
        foreach (var e in catalog.MapsById.Values)
        {
            if (!string.IsNullOrWhiteSpace(e.MapId) && e.MapId.Contains(idContains, StringComparison.OrdinalIgnoreCase))
            {
                return e.MapId;
            }

            if (!string.IsNullOrWhiteSpace(e.Name) && e.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
            {
                return e.MapId;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds a lookup from map pretty-name (lowercased) to canonical map id, but only for pretty-names
    /// that uniquely identify a single map. If a pretty-name is shared by multiple maps, it is excluded.
    /// </summary>
    private static IReadOnlyDictionary<string, string> BuildUniquePrettyNameIndex(MapCatalog? catalog)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (catalog is null)
        {
            return result;
        }

        // First collect candidate mappings and track collisions.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var map in catalog.MapsById.Values)
        {
            if (string.IsNullOrWhiteSpace(map.Name))
            {
                continue;
            }

            var key = map.Name.Trim();

            if (!counts.TryGetValue(key, out var c))
            {
                counts[key] = 1;
                first[key] = map.MapId;
            }
            else
            {
                counts[key] = c + 1;
            }
        }

        // Only include unique pretty names.
        foreach (var kvp in counts)
        {
            if (kvp.Value == 1 && first.TryGetValue(kvp.Key, out var id))
            {
                result[kvp.Key] = id;
            }
        }

        return result;
    }
}
