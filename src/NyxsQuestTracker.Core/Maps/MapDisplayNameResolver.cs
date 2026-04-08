using System;
using System.Collections.Generic;
using System.Linq;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Fallback map-name resolver for places where the SPT location catalog is missing or unavailable.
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

    private static readonly Dictionary<string, string> s_aliasToCanonicalId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["custom"] = "bigmap",
            ["customs"] = "bigmap",
            ["reserve"] = "rezervbase",
            ["labs"] = "laboratory",
            ["lab"] = "laboratory",
            ["streets"] = "tarkovstreets",
            ["groundzero"] = "sandbox",
            // Treat Ground Zero variants as the same map.
            ["sandbox_high"] = "sandbox",
            // Labyrinth sometimes shows up as a MongoId-style token in source data.
            ["labyrinth"] = "labyrinth",
            ["6733700029c367a3d40b02af"] = "labyrinth",
            ["terminal"] = "terminal",
        };
    private static readonly Dictionary<string, string> s_names =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Main EFT maps (SPT ids and common short ids)
            ["bigmap"] = "Customs",
            ["factory4_day"] = "Factory (Day)",
            ["factory4_night"] = "Factory (Night)",
            ["woods"] = "Woods",
            ["interchange"] = "Interchange",
            ["shoreline"] = "Shoreline",
            ["rezervbase"] = "Reserve",
            ["lighthouse"] = "Lighthouse",
            ["tarkovstreets"] = "Streets of Tarkov",
            // Ground Zero is handled as one map for quest resolution.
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
            ["labs"] = "The Lab",
            ["lab"] = "The Lab",
            ["streets"] = "Streets of Tarkov",
            ["groundzero"] = "Ground Zero",
            ["labyrinth"] = "Labyrinth",
            ["terminal"] = "Terminal",
        };

    // Map ids for common display names.
    // Keep this list small; it is only a fallback for locale-hint parsing.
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
    /// Returns a display name for a map id when known; otherwise <c>null</c>.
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
    /// Tries to map a display name or alias back to a map id.
    /// Returns <c>null</c> when the input does not match anything known.
    /// </summary>
    public static string? TryGetCanonicalMapId(string? nameOrAlias)
    {
        if (string.IsNullOrWhiteSpace(nameOrAlias))
        {
            return null;
        }

        var token = nameOrAlias.Trim();

        // Treat Ground Zero high/low variants as the same map.
        if (token.Equals("sandbox_high", StringComparison.OrdinalIgnoreCase))
        {
            return "sandbox";
        }

        // Direct map id.
        if (s_knownCanonicalIds.Contains(token))
        {
            return token;
        }

        // Common aliases.
        if (s_aliasToCanonicalId.TryGetValue(token, out var byAlias) && !string.IsNullOrWhiteSpace(byAlias))
        {
            return byAlias;
        }

        // Direct id or alias match.
        if (s_names.TryGetValue(token, out _))
        {
            // Keep direct ids as-is. Otherwise, use the alias map.
            return s_knownCanonicalIds.Contains(token)
                ? token
                : (s_aliasToCanonicalId.TryGetValue(token, out var c) ? c : token);
        }

        // Display name -> map id.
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
    /// Returns all display names known to the resolver.
    /// </summary>
    public static IReadOnlyList<string> AllDisplayNames()
        => s_canonicalByPrettyName.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
}
