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
    private readonly SptLocationDbExtractCatalogProvider _extractCatalogProvider;

    /// <summary>Creates the objective map lookup tables.</summary>
    public ObjectiveMapTables(
        QuestZoneCatalogService questZones,
        MapLocaleResolver mapLocale,
        SptLocationDbExtractCatalogProvider extractCatalogProvider)
    {
        _questZones = questZones;
        _mapLocale = mapLocale;
        _extractCatalogProvider = extractCatalogProvider;
    }

    /// <summary>Resolves a zone id used by place/beacon conditions to a map reference.</summary>
    public MapRefDto ResolvePlaceItemZoneId(string? zoneId)
    {
        return ResolvePlaceItemZoneId(zoneId, questId: null, objectiveId: null);
    }

    /// <summary>Resolves a zone id used by place/beacon conditions to a map reference with objective provenance.</summary>
    public MapRefDto ResolvePlaceItemZoneId(string? zoneId, string? objectiveId)
    {
        return ResolvePlaceItemZoneId(zoneId, TryExtractQuestIdFromObjectiveId(objectiveId), objectiveId);
    }

    /// <summary>Resolves a zone id used by place/beacon conditions to a map reference with quest/objective provenance.</summary>
    public MapRefDto ResolvePlaceItemZoneId(string? zoneId, string? questId, string? objectiveId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(zoneId, questId, objectiveId);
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

        var catalog = _extractCatalogProvider.GetOrLoad();
        if (catalog is null)
        {
            return new MapRefDto(Id: null, Name: null, Source: MapSource.CatalogUnavailable);
        }

        if (!catalog.TryResolve(token, preferredCanonicalMapId, out var mapId) || string.IsNullOrWhiteSpace(mapId))
        {
            // If the exit name is known but ambiguous across multiple maps, surface a deterministic MultipleMaps result
            // rather than Unresolved so the UI can display all candidates.
            if (catalog.AmbiguousExitNames.TryGetValue(token, out var candidates) && candidates is not null && candidates.Count > 0)
            {
                var ids = new List<string>(candidates.Count);
                var names = new List<string>(candidates.Count);

                for (var i = 0; i < candidates.Count; i++)
                {
                    var candidate = candidates[i];
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        continue;
                    }

					var candidateCanonical = MapIdentityRegistry.TryResolveCanonicalId(candidate) ?? candidate;
					if (string.IsNullOrWhiteSpace(candidateCanonical))
                    {
                        continue;
                    }

					if (!ids.Contains(candidateCanonical, System.StringComparer.OrdinalIgnoreCase))
                    {
						ids.Add(candidateCanonical);
						names.Add(_mapLocale.GetDisplayName(candidateCanonical) ?? candidateCanonical);
                    }
                }

                if (ids.Count > 0)
                {
                    return new MapRefDto(
                        Id: null,
                        Name: null,
                        Source: MapSource.MultipleMaps,
                        Ids: ids,
                        Names: names);
                }
            }

            return Unresolved();
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
        return string.IsNullOrWhiteSpace(canonical)
            ? Unresolved()
            : new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ExitName);
    }
    /// <summary>Resolves a zone id used by in-zone conditions to a map reference.</summary>
    public MapRefDto ResolveInZoneZoneId(string? zoneId)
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

        if (token.Contains(","))
        {
            return Unresolved();
        }

        var mapId = _questZones.TryResolveMapId(token);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
        return string.IsNullOrWhiteSpace(canonical)
            ? Unresolved()
            : new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.ZoneId);
    }

    private static string? TryExtractQuestIdFromObjectiveId(string? objectiveId)
    {
        if (string.IsNullOrWhiteSpace(objectiveId))
        {
            return null;
        }

        var token = objectiveId.Trim();
        var sep = token.IndexOf(':');
        if (sep <= 0)
        {
            return null;
        }

        var questId = token[..sep].Trim();
        return questId.Length == 0 ? null : questId;
    }

    /// <summary>Creates an Unresolved map reference.</summary>
    public static MapRefDto Unresolved() => new(Id: null, Name: null, Source: MapSource.Unresolved);

    /// <summary>Creates an Any Location synthetic map reference.</summary>
    public static MapRefDto AnyLocation() => new(Id: MapConstants.AnyLocationId, Name: "Any Location", Source: MapSource.RuleBased);

    /// <summary>Creates a No Map synthetic map reference.</summary>
    public static MapRefDto NoMap() => new(Id: MapConstants.NoMapId, Name: "No Location", Source: MapSource.RuleBased);

    /// <summary>Creates a Hideout synthetic map reference.</summary>
    public static MapRefDto Hideout() => new(Id: MapConstants.HideoutId, Name: "Hideout", Source: MapSource.RuleBased);

    /// <summary>Creates an Arena synthetic map reference.</summary>
    public static MapRefDto Arena() => new(Id: MapConstants.ArenaId, Name: "Arena", Source: MapSource.RuleBased);
}
