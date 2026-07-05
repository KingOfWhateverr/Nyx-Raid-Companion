using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

// Resolve zone and exit tokens through the quest-zone catalog.
// Leave unknown tokens unresolved so missing mappings stay visible in the UI.
[Injectable(InjectionType.Singleton)]
public sealed class ObjectiveMapTables
{
    private readonly QuestZoneCatalogService _questZones;
    private readonly MapLocaleResolver _mapLocale;

    public ObjectiveMapTables(
        QuestZoneCatalogService questZones,
        MapLocaleResolver mapLocale)
    {
        _questZones = questZones;
        _mapLocale = mapLocale;
    }

    public MapRefDto ResolvePlaceItemZoneId(string? zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(zoneId, questId, conditionId);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;

        if (!string.IsNullOrWhiteSpace(canonical))
        {
            return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
        }

        // If the zone token maps to more than one place, return MultipleMaps.
        var candidates = _questZones.TryResolveMapIds(zoneId, questId, conditionId);
        return ResolveMultipleMaps(candidates);
    }

    public MapRefDto ResolveVisitZoneId(string? target, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(target, questId, conditionId);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;

        if (!string.IsNullOrWhiteSpace(canonical))
        {
            return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
        }

        var candidates = _questZones.TryResolveMapIds(target, questId, conditionId);
        return ResolveMultipleMaps(candidates);
    }

    public MapRefDto ResolveExfilId(string? exfilIdOrName)
    {
        return ResolveExfilId(exfilIdOrName, preferredCanonicalMapId: null);
    }

    public MapRefDto ResolveExfilId(string? exfilIdOrName, string? preferredCanonicalMapId)
    {
        if (string.IsNullOrWhiteSpace(exfilIdOrName))
        {
            return Unresolved();
        }

        var token = exfilIdOrName.Trim();
        if (token.Length == 0)
        {
            return Unresolved();
        }

        // Exit names now resolve through quest-zones catalog entries (zone tokens with type "exit").
        var mapId = _questZones.TryResolveMapId(token);

        if (!string.IsNullOrWhiteSpace(mapId))
        {
            var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
            if (!string.IsNullOrWhiteSpace(canonical))
            {
                return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ExitName);
            }
        }

        // If the exit token maps to more than one place, return MultipleMaps.
        var candidates = _questZones.TryResolveMapIds(token);
        return ResolveMultipleMaps(candidates);
    }

    public MapRefDto ResolveInZoneZoneId(string? zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        // ConditionFlattener stores zoneIds as a comma-delimited string.
        // Only resolve a single zone here. Multiple zoneIds stay unresolved.
        var token = zoneId.Trim();
        if (token.Length == 0)
        {
            return Unresolved();
        }

        if (token.Contains(','))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(token, questId, conditionId);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;

        if (!string.IsNullOrWhiteSpace(canonical))
        {
            return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
        }

        var candidates = _questZones.TryResolveMapIds(token, questId, conditionId);
        return ResolveMultipleMaps(candidates);
    }

    // Bot roles are curated by hand in Assets/quest-zones.master.json.
    // If none resolve, keep this as Any Location instead of guessing.
    public MapRefDto ResolveBotRoles(IReadOnlyList<string>? botRoles, string questId, string conditionId)
    {
        if (botRoles is null || botRoles.Count == 0)
        {
            return AnyLocation();
        }

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var role in botRoles)
        {
            if (string.IsNullOrWhiteSpace(role))
            {
                continue;
            }

            var key = role.Trim();
            if (key.Length == 0)
            {
                continue;
            }

            // Prefer a single mapped role when one exists.
            var mapId = _questZones.TryResolveMapId(key, questId, conditionId);
            if (!string.IsNullOrWhiteSpace(mapId))
            {
                var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
                if (!string.IsNullOrWhiteSpace(canonical))
                {
                    candidates.Add(canonical);
                }

                continue;
            }

            // Otherwise keep all mapped candidates, including multi-map roles like cultists/raiders.
            foreach (var c in _questZones.TryResolveMapIds(key, questId, conditionId))
            {
                var canonical = MapIdentityRegistry.TryResolveCanonicalId(c) ?? c;
                if (!string.IsNullOrWhiteSpace(canonical))
                {
                    candidates.Add(canonical);
                }
            }
        }

        if (candidates.Count == 0)
        {
            return AnyLocation();
        }

        if (candidates.Count == 1)
        {
            var id = candidates.First();
            return new MapRefDto(Id: id, Name: _mapLocale.GetDisplayName(id), Source: MapSource.ZoneId);
        }

        var list = candidates.ToList();
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return ResolveMultipleMaps(list);
    }


    private MapRefDto ResolveMultipleMaps(IReadOnlyList<string> candidateMapIds)
    {
        if (candidateMapIds is null || candidateMapIds.Count == 0)
        {
            return Unresolved();
        }

        var ids = new List<string>();
        foreach (var raw in candidateMapIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var canonical = MapIdentityRegistry.TryResolveCanonicalId(raw) ?? raw;
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            if (!ids.Contains(canonical, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(canonical);
            }
        }

        if (ids.Count == 0)
        {
            return Unresolved();
        }

        if (ids.Count == 1)
        {
            var id = ids[0];
            return new MapRefDto(Id: id, Name: _mapLocale.GetDisplayName(id), Source: MapSource.ZoneId);
        }

        ids.Sort(StringComparer.OrdinalIgnoreCase);
        var names = ids.Select(id => _mapLocale.GetDisplayName(id) ?? id).ToList();
        return new MapRefDto(Id: null, Name: null, Source: MapSource.MultipleMaps, Ids: ids, Names: names);
    }

    public static MapRefDto Unresolved() => new(Id: null, Name: null, Source: MapSource.Unresolved);

    public static MapRefDto AnyLocation() => new(Id: MapConstants.AnyLocationId, Name: "Any Location", Source: MapSource.RuleBased);

    public static MapRefDto Skill() => new(Id: MapConstants.SkillId, Name: MapConstants.SkillName, Source: MapSource.RuleBased);

    public static MapRefDto Quest() => new(Id: MapConstants.QuestId, Name: MapConstants.QuestName, Source: MapSource.RuleBased);

    public static MapRefDto Loyalty() => new(Id: MapConstants.LoyaltyId, Name: MapConstants.LoyaltyName, Source: MapSource.RuleBased);

    public static MapRefDto Gunsmith() => new(Id: MapConstants.GunsmithId, Name: MapConstants.GunsmithName, Source: MapSource.RuleBased);

    public static MapRefDto Sell() => new(Id: MapConstants.SellId, Name: MapConstants.SellName, Source: MapSource.RuleBased);

    public static MapRefDto Equipment() => new(Id: MapConstants.EquipmentId, Name: MapConstants.EquipmentName, Source: MapSource.RuleBased);

    public static MapRefDto NoMap() => new(Id: MapConstants.NoMapId, Name: "No Location", Source: MapSource.RuleBased);

    public static MapRefDto Hideout() => new(Id: MapConstants.HideoutId, Name: "Hideout", Source: MapSource.RuleBased);

    public static MapRefDto Arena() => new(Id: MapConstants.ArenaId, Name: "Arena", Source: MapSource.RuleBased);

    public static MapRefDto HandIn() => new(Id: MapConstants.HandInId, Name: "Hand In", Source: MapSource.RuleBased);
}
