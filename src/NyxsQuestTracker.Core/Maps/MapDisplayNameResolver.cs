using System;
using System.Collections.Generic;
using System.Linq;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Fallback map-name resolver for places where the SPT location catalog is missing or unavailable.
/// </summary>
public static class MapDisplayNameResolver
{
    private static readonly Dictionary<string, string> s_namesByCanonicalId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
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
            ["laboratory"] = "The Lab",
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

    public static string? TryGetDisplayName(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return null;
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId);
        return canonical is not null && s_namesByCanonicalId.TryGetValue(canonical, out var name)
            ? name
            : null;
    }

    public static string? TryGetCanonicalMapId(string? nameOrAlias)
    {
        if (string.IsNullOrWhiteSpace(nameOrAlias))
        {
            return null;
        }

        var token = nameOrAlias.Trim();

        var canonicalId = MapIdentityRegistry.TryResolveCanonicalId(token);
        if (canonicalId is not null)
        {
            return canonicalId;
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

    public static IReadOnlyList<string> AllDisplayNames()
        => s_canonicalByPrettyName.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
}
