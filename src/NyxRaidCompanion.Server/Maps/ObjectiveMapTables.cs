using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Maps;

// Resolve zones, exits, boss roles, and task items via flat overrides + live SPT location signals.
// Unresolved leaves continue through task-level dbLocation, sibling inference, and guarded locale hints.
[Injectable(InjectionType.Singleton)]
public sealed class ObjectiveMapTables
{
    private readonly TaskMapOverrideCatalog _overrides;
    private readonly SptLocationMapSignalCatalog _signals;
    private readonly MapLocaleResolver _mapLocale;

    public ObjectiveMapTables(
        TaskMapOverrideCatalog overrides,
        SptLocationMapSignalCatalog signals,
        MapLocaleResolver mapLocale)
    {
        _overrides = overrides;
        _signals = signals;
        _mapLocale = mapLocale;
    }

    public bool TryResolveScopedOverride(string? taskId, string? conditionId, out MapRefDto mapRef)
    {
        if (_overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            mapRef = ResolveCandidateMaps(scopedMaps, MapSource.ZoneId);
            return mapRef.Source != MapSource.Unresolved;
        }

        mapRef = Unresolved();
        return false;
    }

    public MapRefDto ResolvePlaceItemZoneId(
        string? zoneId,
        string taskId,
        string conditionId,
        string? preferredMapId = null)
    {
        if (_overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(scopedMaps, preferredMapId), MapSource.ZoneId);
        }

        var token = zoneId?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return Unresolved();
        }

        if (_overrides.TryResolveToken(token, out var overrideMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(overrideMaps, preferredMapId), MapSource.ZoneId);
        }

        if (_signals.TryGetMapsForCustomZone(token, out var customZoneMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(customZoneMaps, preferredMapId), MapSource.ZoneId);
        }

        if (_signals.TryGetMapsForTaskItemTpl(token, out var lootMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(lootMaps, preferredMapId), MapSource.ZoneId);
        }

        return Unresolved();
    }

    public MapRefDto ResolveVisitZoneId(string? target, string taskId, string conditionId)
    {
        if (_overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            return ResolveCandidateMaps(scopedMaps, MapSource.ZoneId);
        }

        var token = target?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return Unresolved();
        }

        if (_overrides.TryResolveToken(token, out var overrideMaps))
        {
            return ResolveCandidateMaps(overrideMaps, MapSource.ZoneId);
        }

        if (_signals.TryGetMapsForCustomZone(token, out var customZoneMaps))
        {
            return ResolveCandidateMaps(customZoneMaps, MapSource.ZoneId);
        }

        return Unresolved();
    }

    public MapRefDto ResolveExfilId(string? exfilIdOrName)
        => ResolveExfilId(exfilIdOrName, preferredMapId: null, taskId: null, conditionId: null);

    public MapRefDto ResolveExfilId(
        string? exfilIdOrName,
        string? preferredMapId,
        string? taskId = null,
        string? conditionId = null)
    {
        if (!string.IsNullOrWhiteSpace(taskId) &&
            !string.IsNullOrWhiteSpace(conditionId) &&
            _overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(scopedMaps, preferredMapId), MapSource.ExitName);
        }

        var token = exfilIdOrName?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return Unresolved();
        }

        if (_overrides.TryResolveToken(token, out var overrideMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(overrideMaps, preferredMapId), MapSource.ExitName);
        }

        if (_signals.TryGetMapsForExtract(token, out var extractMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(extractMaps, preferredMapId), MapSource.ExitName);
        }

        return Unresolved();
    }

    public MapRefDto ResolveInZoneZoneId(string? zoneId, string taskId, string conditionId)
    {
        if (_overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            return ResolveCandidateMaps(scopedMaps, MapSource.ZoneId);
        }

        var token = zoneId?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return Unresolved();
        }

        if (_overrides.TryResolveToken(token, out var overrideMaps))
        {
            return ResolveCandidateMaps(overrideMaps, MapSource.ZoneId);
        }

        if (_signals.TryGetMapsForCustomZone(token, out var customZoneMaps))
        {
            return ResolveCandidateMaps(customZoneMaps, MapSource.ZoneId);
        }

        if (!token.Contains(','))
        {
            return Unresolved();
        }

        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!_overrides.TryResolveToken(part, out var partMaps)
                && !_signals.TryGetMapsForCustomZone(part, out partMaps))
            {
                return Unresolved();
            }

            foreach (var map in partMaps)
            {
                if (seen.Add(map))
                {
                    merged.Add(map);
                }
            }
        }

        return merged.Count > 0
            ? ResolveCandidateMaps(merged, MapSource.ZoneId)
            : Unresolved();
    }

    public MapRefDto ResolveBotRoles(
        IReadOnlyList<string>? botRoles,
        string taskId,
        string conditionId,
        string? preferredMapId = null)
    {
        if (_overrides.TryResolveScoped(taskId, conditionId, out var scopedMaps))
        {
            return ResolveCandidateMaps(NarrowWithPreferred(scopedMaps, preferredMapId), MapSource.ZoneId);
        }

        if (botRoles is null || botRoles.Count == 0)
        {
            return Unresolved();
        }

        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var role in botRoles)
        {
            var key = role?.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            if (_overrides.TryResolveToken(key, out var overrideMaps))
            {
                AddDistinct(overrideMaps, candidates, seen);
                continue;
            }

            if (_signals.TryGetMapsForBossRole(key, out var signalMaps))
            {
                AddDistinct(signalMaps, candidates, seen);
            }
        }

        if (candidates.Count == 0)
        {
            return Unresolved();
        }

        return ResolveCandidateMaps(NarrowWithPreferred(candidates, preferredMapId), MapSource.ZoneId);
    }

    internal MapRefDto ResolveCandidateMaps(IReadOnlyList<string> candidateMapIds, MapSource singleSource)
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

            var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(raw) ?? raw;
            if (!string.IsNullOrWhiteSpace(resolvedMapId) && !ids.Contains(resolvedMapId, StringComparer.OrdinalIgnoreCase))
            {
                ids.Add(resolvedMapId);
            }
        }

        if (ids.Count == 0)
        {
            return Unresolved();
        }

        if (ids.Count == 1)
        {
            var id = ids[0];
            return new MapRefDto(Id: id, Name: _mapLocale.GetDisplayName(id), Source: singleSource);
        }

        ids.Sort(StringComparer.OrdinalIgnoreCase);
        var names = ids.Select(id => _mapLocale.GetDisplayName(id) ?? id).ToList();
        return new MapRefDto(Id: null, Name: null, Source: MapSource.MultipleMaps, Ids: ids, Names: names);
    }

    private static IReadOnlyList<string> NarrowWithPreferred(
        IReadOnlyList<string> candidates,
        string? preferredMapId)
    {
        if (candidates.Count <= 1 || string.IsNullOrWhiteSpace(preferredMapId))
        {
            return candidates;
        }

        var resolvedPreferred = MapIdentityRegistry.TryResolveCanonicalId(preferredMapId) ?? preferredMapId.Trim();
        foreach (var candidate in candidates)
        {
            if (string.Equals(candidate, resolvedPreferred, StringComparison.OrdinalIgnoreCase))
            {
                return new[] { candidate };
            }
        }

        return candidates;
    }

    private static void AddDistinct(IEnumerable<string> source, List<string> target, HashSet<string> seen)
    {
        foreach (var item in source)
        {
            if (!string.IsNullOrWhiteSpace(item) && seen.Add(item))
            {
                target.Add(item);
            }
        }
    }

    public static MapRefDto Unresolved() => new(Id: null, Name: null, Source: MapSource.Unresolved);

    public static MapRefDto AnyLocation() => new(Id: MapConstants.AnyLocationId, Name: "Any Location", Source: MapSource.RuleBased);

    public static MapRefDto Skill() => new(Id: MapConstants.SkillId, Name: MapConstants.SkillName, Source: MapSource.RuleBased);

    public static MapRefDto Task() => new(Id: MapConstants.TaskId, Name: MapConstants.TaskName, Source: MapSource.RuleBased);

    public static MapRefDto Loyalty() => new(Id: MapConstants.LoyaltyId, Name: MapConstants.LoyaltyName, Source: MapSource.RuleBased);

    public static MapRefDto Gunsmith() => new(Id: MapConstants.GunsmithId, Name: MapConstants.GunsmithName, Source: MapSource.RuleBased);

    public static MapRefDto Sell() => new(Id: MapConstants.SellId, Name: MapConstants.SellName, Source: MapSource.RuleBased);

    public static MapRefDto Equipment() => new(Id: MapConstants.EquipmentId, Name: MapConstants.EquipmentName, Source: MapSource.RuleBased);

    public static MapRefDto Hideout() => new(Id: MapConstants.HideoutId, Name: "Hideout", Source: MapSource.RuleBased);

    public static MapRefDto Arena() => new(Id: MapConstants.ArenaId, Name: "Arena", Source: MapSource.RuleBased);

    public static MapRefDto HandIn() => new(Id: MapConstants.HandInId, Name: "Hand In", Source: MapSource.RuleBased);
}
