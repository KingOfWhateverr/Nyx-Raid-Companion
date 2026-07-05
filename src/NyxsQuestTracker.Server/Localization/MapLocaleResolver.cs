using System;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Maps;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Locale-backed map display-name resolver.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class MapLocaleResolver
{
    private readonly IGlobalLocaleCatalog _locale;

    /// <summary>
    /// Creates a map locale resolver.
    /// </summary>
    /// <param name="locale">Locale catalog used for lookups.</param>
    public MapLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    /// <summary>
    /// Resolves a localized map display name from map id or alias.
    /// </summary>
    /// <param name="mapIdOrAlias">Map id or alias token.</param>
    public string GetDisplayName(string? mapIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(mapIdOrAlias))
        {
            return "Unresolved";
        }

        var token = mapIdOrAlias.Trim();

        // Synthetic buckets.
        if (string.Equals(token, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.AnyLocationName;
        if (string.Equals(token, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.SkillName;
        if (string.Equals(token, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.QuestName;
        if (string.Equals(token, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.LoyaltyName;
        if (string.Equals(token, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.GunsmithName;
        if (string.Equals(token, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.SellName;
        if (string.Equals(token, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.EquipmentName;
        if (string.Equals(token, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.NoMapName;
        if (string.Equals(token, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.HideoutName;
        if (string.Equals(token, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.ArenaName;
        if (string.Equals(token, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
            return MapConstants.HandInName;
        if (string.Equals(token, "__unresolved__", StringComparison.OrdinalIgnoreCase))
            return "Unresolved";

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(token) ?? token;
        var localeKey = MapIdentityRegistry.TryGetLocaleKey(canonical) ?? canonical;

        if (_locale.TryGet(localeKey, out var localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        // Some maps have locale entries keyed by MongoId. Try that as a last-resort.
        if (_locale.TryGet(token, out localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        // Final fallback: English hardcoded names for canonical ids.
        if (EnglishFallbacks.TryGetMapName(canonical, out var english))
        {
            return english;
        }

        return canonical;
    }
}
