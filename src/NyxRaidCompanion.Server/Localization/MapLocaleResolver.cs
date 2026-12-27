using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class MapLocaleResolver
{
    private static readonly FrozenDictionary<string, string> s_syntheticPhraseKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [MapConstants.AnyLocationId] = "map.any_location",
            [MapConstants.SkillId] = "map.skill_progress",
            [MapConstants.TaskId] = "map.task_progress",
            [MapConstants.LoyaltyId] = "map.loyalty_progress",
            [MapConstants.GunsmithId] = "map.gunsmith_progress",
            [MapConstants.SellId] = "map.sell_progress",
            [MapConstants.EquipmentId] = "map.equipment_progress",
            [MapConstants.NoMapId] = "map.no_map",
            [MapConstants.HideoutId] = "map.hideout",
            [MapConstants.ArenaId] = "map.arena",
            [MapConstants.HandInId] = "map.hand_in",
            ["__unresolved__"] = "map.unresolved",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly IGlobalLocaleCatalog _locale;

    public MapLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    public string GetDisplayName(string? mapIdOrAlias)
    {
        var activeLocale = _locale.ActiveLocaleCode;
        if (string.IsNullOrWhiteSpace(mapIdOrAlias))
        {
            return ServerPhraseCatalog.Get(activeLocale, "map.unresolved");
        }

        var token = mapIdOrAlias.Trim();

        if (s_syntheticPhraseKeys.TryGetValue(token, out var phraseKey))
        {
            return ServerPhraseCatalog.Get(activeLocale, phraseKey);
        }

        var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(token) ?? token;
        var localeKey = MapIdentityRegistry.TryGetLocaleKey(resolvedMapId) ?? resolvedMapId;

        if (_locale.TryGet(localeKey, out var localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        // Some maps have locale entries keyed by MongoId. Try that as a last-resort.
        if (_locale.TryGet(token, out localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        // Final fallback: English hardcoded names for known map IDs.
        if (EnglishFallbacks.TryGetMapName(resolvedMapId, out var english))
        {
            return english;
        }

        return resolvedMapId;
    }
}
