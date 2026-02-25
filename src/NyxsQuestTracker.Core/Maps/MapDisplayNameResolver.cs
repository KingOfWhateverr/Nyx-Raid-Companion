using System;
using System.Collections.Generic;
using System.Linq;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Centralized map display-name resolver. This is the single source of truth for UI-friendly map names
/// when the SPT location DB catalog is unavailable or does not contain a name for a given map id.
/// </summary>
public static class MapDisplayNameResolver
{
    private static readonly HashSet<string> s_knownCanonicalIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "bigmap",
        "factory4_day",
        "factory4_night",
        "woods",
        "interchange",
        "shoreline",
        "rezervbase",
        "lighthouse",
        "tarkovstreets",
        "sandbox",
        "laboratory",
        "terminal",
        "labyrinth",
    };

    private static readonly IReadOnlyDictionary<string, string> s_aliasToCanonicalId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["custom"] = "bigmap",
            ["customs"] = "bigmap",
            ["reserve"] = "rezervbase",
            ["labs"] = "laboratory",
            ["lab"] = "laboratory",
            ["streets"] = "tarkovstreets",
            ["groundzero"] = "sandbox",
            // Collapse Ground Zero variants to a single logical identifier.
            ["sandbox_high"] = "sandbox",
            // Labyrinth: canonical id is "labyrinth"; a MongoId-style id may appear in some sources.
            ["labyrinth"] = "labyrinth",
            ["6733700029c367a3d40b02af"] = "labyrinth",
            ["terminal"] = "terminal",
        };
    private static readonly IReadOnlyDictionary<string, string> s_names =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // EFT main game maps (canonical SPT location ids / common short ids)
            ["bigmap"] = "Customs",
            ["factory4_day"] = "Factory (Day)",
            ["factory4_night"] = "Factory (Night)",
            ["woods"] = "Woods",
            ["interchange"] = "Interchange",
            ["shoreline"] = "Shoreline",
            ["rezervbase"] = "Reserve",
            ["lighthouse"] = "Lighthouse",
            ["tarkovstreets"] = "Streets of Tarkov",
            // Ground Zero is treated as a single map for quest resolution.
            ["sandbox"] = "Ground Zero",
            ["sandbox_high"] = "Ground Zero",
            ["laboratory"] = "The Lab",

            // MongoId-style location ids (appear in some quest data and/or location DB folders)
            ["56f40101d2720b2a4d8b45d6"] = "Customs",
            ["55f2d3fd4bdc2d5f408b4567"] = "Factory (Day)",
            ["59fc81d786f774390775787e"] = "Factory (Night)",
            ["5704e3c2d2720bac5b8b4567"] = "Woods",
            ["5714dbc024597771384a510d"] = "Interchange",
            ["5704e554d2720bac5b8b456e"] = "Shoreline",
            ["5704e5fad2720bc05b8b4567"] = "Reserve",
            ["5704e4dad2720bb55b8b4567"] = "Lighthouse",
            ["5714dc692459777137212e12"] = "Streets of Tarkov",
            ["653e6760052c01c1c805532f"] = "Ground Zero",
            ["5b0fc42d86f7744a585f9105"] = "The Lab",

            // Newly introduced / referenced ids
            ["6733700029c367a3d40b02af"] = "Labyrinth",

            // Common target-name / variant keys
            ["custom"] = "Customs",
            ["customs"] = "Customs",
            ["reserve"] = "Reserve",
            ["interchange"] = "Interchange",
            ["labs"] = "The Lab",
            ["lab"] = "The Lab",
            ["streets"] = "Streets of Tarkov",
            ["groundzero"] = "Ground Zero",
            ["labyrinth"] = "Labyrinth",
            ["terminal"] = "Terminal",
        };

    // Canonical ids for common human-facing names.
    // IMPORTANT: This is intentionally small and conservative; it exists to support
    // best-effort locale-hint parsing when the SPT location DB catalog is unavailable.
    private static readonly IReadOnlyDictionary<string, string> s_canonicalByPrettyName =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Customs"] = "bigmap",
            ["Factory (Day)"] = "factory4_day",
            ["Factory (Night)"] = "factory4_night",
            ["Factory"] = "factory4_day", // ambiguous in reality; used only as a last-resort hint.
            ["Woods"] = "woods",
            ["Interchange"] = "interchange",
            ["Shoreline"] = "shoreline",
            ["Reserve"] = "rezervbase",
            ["Lighthouse"] = "lighthouse",
            ["Water treatment plant"] = "lighthouse",
            ["Streets of Tarkov"] = "tarkovstreets",
            ["Streets"] = "tarkovstreets",
            ["Ground Zero (Low)"] = "sandbox",
            ["Ground Zero (High)"] = "sandbox",
            ["Ground Zero"] = "sandbox",
            ["The Lab"] = "laboratory",
            ["Labs"] = "laboratory",
            ["Lab"] = "laboratory",
            ["Laboratory"] = "laboratory",
            ["The Laboratory"] = "laboratory",
            ["Labyrinth"] = "labyrinth",
            ["Terminal"] = "terminal",
        };

    /// <summary>
    /// Returns a pretty display name for a map id when known; otherwise null.
    /// </summary>
    public static string? TryGetDisplayName(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return null;
        }

        return s_names.TryGetValue(mapId.Trim(), out var name) ? name : null;
    }

    /// <summary>
    /// Best-effort canonical-map-id resolution from a human name or alias.
    /// Returns null when the input cannot be mapped.
    /// </summary>
    public static string? TryGetCanonicalMapId(string? nameOrAlias)
    {
        if (string.IsNullOrWhiteSpace(nameOrAlias))
        {
            return null;
        }

        var token = nameOrAlias.Trim();

        // Ground Zero: collapse high/low variants.
        if (token.Equals("sandbox_high", StringComparison.OrdinalIgnoreCase))
        {
            return "sandbox";
        }

        // Direct canonical id.
        if (s_knownCanonicalIds.Contains(token))
        {
            return token;
        }

        // Common short aliases.
        if (s_aliasToCanonicalId.TryGetValue(token, out var byAlias) && !string.IsNullOrWhiteSpace(byAlias))
        {
            return byAlias;
        }

        // Direct id/alias match.
        if (s_names.ContainsKey(token))
        {
            // If the token is a known canonical id, keep it; otherwise treat it as an alias.
            return s_knownCanonicalIds.Contains(token)
                ? token
                : (s_aliasToCanonicalId.TryGetValue(token, out var c) ? c : token);
        }

        // Pretty-name -> canonical id.
        if (s_canonicalByPrettyName.TryGetValue(token, out var canonical) && !string.IsNullOrWhiteSpace(canonical))
        {
            return canonical;
        }

        // Common formatting variant.
        var noSpaces = token.Replace(" ", string.Empty);
        if (!string.Equals(noSpaces, token, StringComparison.OrdinalIgnoreCase))
        {
            if (s_canonicalByPrettyName.TryGetValue(noSpaces, out canonical) && !string.IsNullOrWhiteSpace(canonical))
            {
                return canonical;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns all pretty display names known to the resolver.
    /// </summary>
    public static IReadOnlyList<string> AllDisplayNames()
        => s_canonicalByPrettyName.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
}
