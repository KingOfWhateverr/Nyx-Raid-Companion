using System.Collections.Generic;
using SPTarkov.DI.Annotations;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;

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
    public ObjectiveMapTables(QuestZoneCatalogService questZones, MapLocaleResolver mapLocale)
    {
        _questZones = questZones;
        _mapLocale = mapLocale;
    }

    /// <summary>Resolves a zone id used by place/beacon conditions to a map reference.</summary>
    public MapRefDto ResolvePlaceItemZoneId(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(zoneId);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
        return string.IsNullOrWhiteSpace(canonical)
            ? Unresolved()
            : new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
    }
    /// <summary>Resolves a zone id used by visit conditions to a map reference.</summary>
    public MapRefDto ResolveVisitZoneId(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(target);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
        return string.IsNullOrWhiteSpace(canonical)
            ? Unresolved()
            : new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
    }
    /// <summary>Resolves an exfil identifier to a map reference.</summary>
    public MapRefDto ResolveExfilId(string? exfilIdOrName)
    {
        return AnyLocation();
    }
    /// <summary>Resolves a zone id used by in-zone conditions to a map reference.</summary>
    public MapRefDto ResolveInZoneZoneId(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        // ConditionFlattener tokenizes zoneIds into a comma-delimited string.
        // If any token resolves, we return the first resolved map deterministically by token order.
        foreach (var raw in zoneId.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim();
            if (token.Length == 0)
            {
                continue;
            }

            var mapId = _questZones.TryResolveMapId(token);
            if (!string.IsNullOrWhiteSpace(mapId))
            {
                var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
                return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
            }
        }

        return Unresolved();
    }
    /// <summary>
    /// Synthetic bucket used when an objective can occur on multiple maps or no specific map is required.
    /// </summary>
    public static MapRefDto AnyLocation()
        => new(Id: MapConstants.AnyLocationId, Name: MapConstants.AnyLocationName, Source: MapSource.RuleBased);
    /// <summary>
    /// Synthetic bucket used when an objective is explicitly not associated with a raid location (e.g. menus/turn-ins).
    /// </summary>
    public static MapRefDto NoMap()
        => new(Id: MapConstants.NoMapId, Name: MapConstants.NoMapName, Source: MapSource.RuleBased);
    /// <summary>
    /// Synthetic bucket used for hideout-only objectives.
    /// </summary>
    public static MapRefDto Hideout()
        => new(Id: MapConstants.HideoutId, Name: MapConstants.HideoutName, Source: MapSource.RuleBased);
    /// <summary>
    /// Synthetic bucket used for Arena-only objectives.
    /// </summary>
    public static MapRefDto Arena()
        => new(Id: MapConstants.ArenaId, Name: MapConstants.ArenaName, Source: MapSource.RuleBased);
    /// <summary>
    /// Synthetic bucket used when map resolution failed but a map might exist.
    /// </summary>
    public static MapRefDto Unresolved()
        => new(Id: null, Name: null, Source: MapSource.Unresolved);
}
