using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Canonical map identity registry.
///
/// This is intended to become the single source of truth for:
/// - Canonical map ids (shortnames)
/// - Alias/collapse rules (e.g. sandbox_high -> sandbox)
/// - Stable UI ordering
///
/// Locale is not resolved here yet; display names are handled separately.
/// </summary>
public static class MapIdentityRegistry
{
    /// <summary>
    /// Canonical ids in the desired stable UI ordering.
    /// </summary>
    public static readonly IReadOnlyList<string> CanonicalIdsInUiOrder = new List<string>
    {
        // Common early-game maps first.
        "bigmap",          // Customs
        "factory4_day",    // Factory (Day)
        "factory4_night",  // Factory (Night)
        "woods",
        "interchange",
        "shoreline",
        "rezervbase",      // Reserve
        "lighthouse",
        "tarkovstreets",   // Streets of Tarkov
        "laboratory",      // The Lab
        "sandbox",         // Ground Zero (collapsed)

        // Less-common / future content.
        "terminal",
        "labyrinth",
    };

    private static readonly Dictionary<string, int> s_uiOrderIndex = BuildUiOrderIndex();

    private static readonly IReadOnlyDictionary<string, string> s_aliasToCanonicalId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Common aliases
            ["custom"] = "bigmap",
            ["customs"] = "bigmap",
            ["reserve"] = "rezervbase",
            ["reservebase"] = "rezervbase",
            ["streets"] = "tarkovstreets",
            ["streets of tarkov"] = "tarkovstreets",
            ["groundzero"] = "sandbox",
            ["ground zero"] = "sandbox",
            ["labs"] = "laboratory",
            ["lab"] = "laboratory",

            // Collapse rules
            ["sandbox_high"] = "sandbox",

            // Name-alike / common tokens
            ["labyrinth"] = "labyrinth",
        };

    /// <summary>
    /// Known alias/collapse rules (alias -&gt; canonical map id).
    /// Exposed so server-side catalogs can seed deterministic alias maps without duplicating tables.
    /// </summary>
    public static IReadOnlyDictionary<string, string> AliasToCanonicalId => s_aliasToCanonicalId;

    // MongoId-style location ids appear in some quest data and in some SPT location DB folders.
    private static readonly IReadOnlyDictionary<string, string> s_mongoIdToCanonicalId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["56f40101d2720b2a4d8b45d6"] = "bigmap",
            ["55f2d3fd4bdc2d5f408b4567"] = "factory4_day",
            ["59fc81d786f774390775787e"] = "factory4_night",
            ["5704e3c2d2720bac5b8b4567"] = "woods",
            ["5714dbc024597771384a510d"] = "interchange",
            ["5704e554d2720bac5b8b456e"] = "shoreline",
            ["5704e5fad2720bc05b8b4567"] = "rezervbase",
            ["5704e4dad2720bb55b8b4567"] = "lighthouse",
            ["5714dc692459777137212e12"] = "tarkovstreets",
            ["653e6760052c01c1c805532f"] = "sandbox",
            ["5b0fc42d86f7744a585f9105"] = "laboratory",

            // Labyrinth
            ["6733700029c367a3d40b02af"] = "labyrinth",
        };

    /// <summary>
    /// Known MongoId-style location ids (MongoId -&gt; canonical map id).
    /// Exposed so server-side catalogs can seed deterministic alias maps without duplicating tables.
    /// </summary>
    public static IReadOnlyDictionary<string, string> MongoIdToCanonicalId => s_mongoIdToCanonicalId;

    // Map locale keys are usually the canonical short id. Ground Zero is a notable exception.
    private static readonly IReadOnlyDictionary<string, string> s_canonicalToLocaleKey =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // locale keys:
            //   "Sandbox": "Ground Zero"
            //   "Sandbox_high": "Ground Zero"
            ["sandbox"] = "Sandbox",

            // Labyrinth
            ["labyrinth"] = "Labyrinth",
        };

    /// <summary>
    /// Attempts to resolve a canonical map id from a map id, alias, or variant.
    /// Returns null when the input cannot be resolved.
    /// </summary>
    public static string? TryResolveCanonicalId(string? mapIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(mapIdOrAlias))
        {
            return null;
        }

        var token = mapIdOrAlias.Trim();

        // Direct canonical id.
        if (s_uiOrderIndex.TryGetValue(token, out var canonicalIdx) &&
            canonicalIdx >= 0 &&
            canonicalIdx < CanonicalIdsInUiOrder.Count)
        {
            return CanonicalIdsInUiOrder[canonicalIdx];
        }

        // Direct MongoId match.
        if (s_mongoIdToCanonicalId.TryGetValue(token, out var fromMongo) && !string.IsNullOrWhiteSpace(fromMongo))
        {
            return fromMongo;
        }

        if (s_aliasToCanonicalId.TryGetValue(token, out var canonical) && !string.IsNullOrWhiteSpace(canonical))
        {
            return canonical;
        }

        return null;
    }

    /// <summary>
    /// Attempts to resolve a canonical map id from a MongoId-style location id.
    /// </summary>
    public static bool TryResolveCanonicalIdFromMongoId(string? mongoId, out string? canonicalMapId)
    {
        canonicalMapId = null;

        if (string.IsNullOrWhiteSpace(mongoId))
        {
            return false;
        }

        var token = mongoId.Trim();
        if (s_mongoIdToCanonicalId.TryGetValue(token, out var canonical) && !string.IsNullOrWhiteSpace(canonical))
        {
            canonicalMapId = canonical;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolve the global-locale key for a canonical map id.
    /// </summary>
    public static string? TryGetLocaleKey(string? canonicalMapId)
    {
        if (string.IsNullOrWhiteSpace(canonicalMapId))
        {
            return null;
        }

        var id = canonicalMapId.Trim();
        if (s_canonicalToLocaleKey.TryGetValue(id, out var key) && !string.IsNullOrWhiteSpace(key))
        {
            return key;
        }

        // Default: most maps use their internal short id as the locale key.
        return id;
    }

    /// <summary>
    /// Returns a stable UI ordering index for a map id (canonical or alias).
    /// Unknown ids are sorted after known ids.
    /// </summary>
    public static int GetUiOrderIndex(string? mapIdOrAlias)
    {
        var canonical = TryResolveCanonicalId(mapIdOrAlias);
        if (canonical is null)
        {
            return int.MaxValue;
        }

        return s_uiOrderIndex.TryGetValue(canonical, out var idx) ? idx : int.MaxValue;
    }

    private static Dictionary<string, int> BuildUiOrderIndex()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < CanonicalIdsInUiOrder.Count; i++)
        {
            d[CanonicalIdsInUiOrder[i]] = i;
        }

        return d;
    }
}
