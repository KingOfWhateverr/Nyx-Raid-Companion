using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Placeholder lookup tables used for zone-to-map and exit-to-map resolution.
/// </summary>
/// <remarks>
/// At this stage, zone-based lookups intentionally return <c>Unresolved</c> so missing/unknown zone mappings
/// are visible in the UI. These tables exist so the indexer and UI can be built against stable contracts
/// while a client-supplied quest zone catalog is introduced later.
/// </remarks>
[Injectable]
public sealed class ObjectiveMapTables
{
    private readonly QuestZoneCatalogService _questZones;
    private readonly MapLocaleResolver _mapLocale;

    /// <summary>Creates the objective map lookup tables.</summary>
    public ObjectiveMapTables(
        QuestZoneCatalogService questZones,
        MapLocaleResolver mapLocale)
    {
        _questZones = questZones;
        _mapLocale = mapLocale;
    }

    /// <summary>Resolves a zone id used by place/beacon conditions to a map reference.</summary>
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

        // Ambiguous zone token: return a deterministic multiple-maps ref.
        var candidates = _questZones.TryResolveMapIds(zoneId, questId, conditionId);
        return ResolveMultipleMaps(candidates);
    }
    /// <summary>Resolves a zone id used by visit conditions to a map reference.</summary>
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
    /// <summary>Resolves an exfil identifier to a map reference.</summary>
    public MapRefDto ResolveExfilId(string? exfilIdOrName)
    {
        return ResolveExfilId(exfilIdOrName, preferredCanonicalMapId: null);
    }

    /// <summary>Resolves an exfil identifier to a map reference, using a preferred canonical map id to break ties.</summary>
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

        // Ambiguous exit token: return a deterministic multiple-maps ref.
        var candidates = _questZones.TryResolveMapIds(token);
        return ResolveMultipleMaps(candidates);
    }
    /// <summary>Resolves a zone id used by in-zone conditions to a map reference.</summary>
    public MapRefDto ResolveInZoneZoneId(string? zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        // ConditionFlattener tokenizes zoneIds into a comma-delimited string.
        // Only resolve when a single zoneId is present (deterministic).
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

    /// <summary>
    /// Resolves a kill target bot role (from Kills.savageRole[]) to a map reference using the quest-zones catalog.
    /// <para>
    /// Bot roles are curated by hand in <c>Assets/quest-zones.master.json</c> under the <c>bot</c> bucket for each map.
    /// If no roles are mapped, this returns Any Location.
    /// </para>
    /// </summary>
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

            // Prefer unique resolution for the role.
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

            // Fall back to all candidates (supports multi-map roles like cultists/raiders).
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

    /// <summary>Creates an Unresolved map reference.</summary>
    public static MapRefDto Unresolved() => new(Id: null, Name: null, Source: MapSource.Unresolved);

    /// <summary>Creates an Any Location synthetic map reference.</summary>
    public static MapRefDto AnyLocation() => new(Id: MapConstants.AnyLocationId, Name: "Any Location", Source: MapSource.RuleBased);

    /// <summary>Creates a skill-progress synthetic map reference.</summary>
    public static MapRefDto Skill() => new(Id: MapConstants.SkillId, Name: MapConstants.SkillName, Source: MapSource.RuleBased);

    /// <summary>Creates a quest-progress synthetic map reference.</summary>
    public static MapRefDto Quest() => new(Id: MapConstants.QuestId, Name: MapConstants.QuestName, Source: MapSource.RuleBased);

    /// <summary>Creates a loyalty-progress synthetic map reference.</summary>
    public static MapRefDto Loyalty() => new(Id: MapConstants.LoyaltyId, Name: MapConstants.LoyaltyName, Source: MapSource.RuleBased);

    /// <summary>Creates a gunsmith-progress synthetic map reference.</summary>
    public static MapRefDto Gunsmith() => new(Id: MapConstants.GunsmithId, Name: MapConstants.GunsmithName, Source: MapSource.RuleBased);

    /// <summary>Creates a sell-progress synthetic map reference.</summary>
    public static MapRefDto Sell() => new(Id: MapConstants.SellId, Name: MapConstants.SellName, Source: MapSource.RuleBased);

    /// <summary>Creates an equipment-progress synthetic map reference.</summary>
    public static MapRefDto Equipment() => new(Id: MapConstants.EquipmentId, Name: MapConstants.EquipmentName, Source: MapSource.RuleBased);

    /// <summary>Creates a No Map synthetic map reference.</summary>
    public static MapRefDto NoMap() => new(Id: MapConstants.NoMapId, Name: "No Location", Source: MapSource.RuleBased);

    /// <summary>Creates a Hideout synthetic map reference.</summary>
    public static MapRefDto Hideout() => new(Id: MapConstants.HideoutId, Name: "Hideout", Source: MapSource.RuleBased);

    /// <summary>Creates an Arena synthetic map reference.</summary>
    public static MapRefDto Arena() => new(Id: MapConstants.ArenaId, Name: "Arena", Source: MapSource.RuleBased);

    /// <summary>Creates a Hand In synthetic map reference.</summary>
    public static MapRefDto HandIn() => new(Id: MapConstants.HandInId, Name: "Hand In", Source: MapSource.RuleBased);
}
