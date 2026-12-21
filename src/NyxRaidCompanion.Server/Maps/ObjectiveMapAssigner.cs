using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed partial class ObjectiveMapAssigner
{
    private readonly ObjectiveMapTables _tables;
    private readonly MapLocaleResolver _mapLocale;

    public ObjectiveMapAssigner(ObjectiveMapTables tables, MapLocaleResolver mapLocale)
    {
        _tables = tables;
        _mapLocale = mapLocale;
    }

    public MapRefDto ResolveMap(string taskId, TaskIndexObjectiveLeafDto leaf, string? dbLocation = null)
    {
        var type = (leaf.ConditionType ?? string.Empty).Trim();
        var hasTaskItemOnlyRequirement = HasTaskItemOnlyRequirement(leaf);

        // 1. Non-map synthetic categories.
        if (TryResolveSyntheticCategory(type, out var synthetic))
        {
            return synthetic;
        }

        // 2. Explicit CounterCreator Location condition (and Location / ExitStatus.target) before task-level dbLocation.
        if (TryResolveExplicitLocationCondition(type, leaf, hasTaskItemOnlyRequirement, out var explicitLocation))
        {
            return explicitLocation;
        }

        // 3 & 4. Scoped/token overrides first, then live SPT location signals (with concrete dbLocation narrowing).
        var preferredDbMapId = TryGetSingleCanonicalMapId(dbLocation);

        if (_tables.TryResolveScopedOverride(taskId, leaf.ConditionId, out var scopedOverride))
        {
            return scopedOverride;
        }

        var tokenOrSignalResolved = ResolveByOverridesAndLiveSignals(type, taskId, leaf, preferredDbMapId);
        if (tokenOrSignalResolved.Source != MapSource.Unresolved)
        {
            return tokenOrSignalResolved;
        }

        // 5. Task-level dbLocation (when non-empty and != "any").
        if (!string.IsNullOrWhiteSpace(dbLocation) &&
            !dbLocation.Trim().Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            var taskLocation = ResolveFromLocationIdHint(dbLocation, MapSource.LocationId);
            if (taskLocation is not null && taskLocation.Source != MapSource.Unresolved)
            {
                return taskLocation;
            }
        }

        return ObjectiveMapTables.Unresolved();
    }

    public MapRefDto? TryResolveLocaleHint(string? objectiveText)
    {
        if (!MapLocaleTextMatcher.TryMatchSingleCanonicalMap(objectiveText, out var matchedCanonicalId))
        {
            return null;
        }

        return new MapRefDto(
            Id: matchedCanonicalId,
            Name: _mapLocale.GetDisplayName(matchedCanonicalId),
            Source: MapSource.LocaleHint);
    }

    private static bool TryResolveSyntheticCategory(string type, out MapRefDto mapRef)
    {
        if (type.StartsWith("Arena", StringComparison.OrdinalIgnoreCase))
        {
            mapRef = ObjectiveMapTables.Arena();
            return true;
        }

        switch (type)
        {
            case "HandoverItem":
            case "handOverItem":
            case "HandOverItem":
            case "ItemHandover":
            case "ItemDelivery":
                mapRef = ObjectiveMapTables.HandIn();
                return true;

            case "Skill":
                mapRef = ObjectiveMapTables.Skill();
                return true;

            case "Quest":
                mapRef = ObjectiveMapTables.Task();
                return true;

            case "TraderLoyalty":
            case "TraderStanding":
                mapRef = ObjectiveMapTables.Loyalty();
                return true;

            case "WeaponAssembly":
                mapRef = ObjectiveMapTables.Gunsmith();
                return true;

            case "SellItemToTrader":
                mapRef = ObjectiveMapTables.Sell();
                return true;

            case "Equipment":
                mapRef = ObjectiveMapTables.Equipment();
                return true;

            case "HideoutArea":
                mapRef = ObjectiveMapTables.Hideout();
                return true;

            default:
                mapRef = ObjectiveMapTables.Unresolved();
                return false;
        }
    }

    private bool TryResolveExplicitLocationCondition(
        string type,
        TaskIndexObjectiveLeafDto leaf,
        bool hasTaskItemOnlyRequirement,
        out MapRefDto resolved)
    {
        if (type.Equals("Location", StringComparison.OrdinalIgnoreCase))
        {
            resolved = ResolveFromLocationIdHint(leaf.Target, MapSource.Alias) ?? ObjectiveMapTables.Unresolved();
            return true;
        }

        if (type.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(leaf.Target) &&
            !leaf.Target.Trim().Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            var exitStatusTarget = ResolveFromLocationIdHint(leaf.Target, MapSource.LocationId);
            if (exitStatusTarget is not null && exitStatusTarget.Source != MapSource.Unresolved)
            {
                resolved = exitStatusTarget;
                return true;
            }
        }

        var isTaskItemFindOrHandIn = hasTaskItemOnlyRequirement && IsFindOrHandInConditionType(type);
        if (!isTaskItemFindOrHandIn &&
            !string.IsNullOrWhiteSpace(leaf.LocationId) &&
            !leaf.LocationId.Trim().Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            var locationConstraint = ResolveFromLocationIdHint(leaf.LocationId, MapSource.LocationId);
            if (locationConstraint is not null && locationConstraint.Source != MapSource.Unresolved)
            {
                resolved = locationConstraint;
                return true;
            }
        }

        resolved = ObjectiveMapTables.Unresolved();
        return false;
    }

    private MapRefDto ResolveByOverridesAndLiveSignals(
        string type,
        string taskId,
        TaskIndexObjectiveLeafDto leaf,
        string? preferredDbMapId)
    {
        switch (type)
        {
            case "FindItem":
            case "CollectItem":
                {
                    var token = !string.IsNullOrWhiteSpace(leaf.ZoneId)
                        ? leaf.ZoneId
                        : TryGetFirstTaskItemTpl(leaf);

                    return !string.IsNullOrWhiteSpace(token)
                        ? _tables.ResolvePlaceItemZoneId(token, taskId, leaf.ConditionId, preferredDbMapId)
                        : ObjectiveMapTables.Unresolved();
                }

            case "LeaveItemAtLocation":
            case "PlaceBeacon":
            case "PlaceItem":
            case "LeaveItemAtLocationCondition":
                return _tables.ResolvePlaceItemZoneId(leaf.ZoneId, taskId, leaf.ConditionId, preferredDbMapId);

            case "LaunchFlare":
            case "LocationTrigger":
            case "VisitPlace":
                return _tables.ResolveVisitZoneId(leaf.Target, taskId, leaf.ConditionId);

            case "InZone":
            case "ConditionInZone":
                return _tables.ResolveInZoneZoneId(leaf.ZoneId, taskId, leaf.ConditionId);

            case "ExitName":
                return _tables.ResolveExfilId(leaf.ExitName ?? leaf.Target, preferredDbMapId, taskId, leaf.ConditionId);

            case "ExitStatus":
                if (!string.IsNullOrWhiteSpace(leaf.ExitName))
                {
                    return _tables.ResolveExfilId(leaf.ExitName, preferredDbMapId, taskId, leaf.ConditionId);
                }

                if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
                {
                    return _tables.ResolveInZoneZoneId(leaf.ZoneId, taskId, leaf.ConditionId);
                }

                return ObjectiveMapTables.Unresolved();

            case "Kills":
                if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
                {
                    var zoneMap = _tables.ResolveInZoneZoneId(leaf.ZoneId, taskId, leaf.ConditionId);
                    if (zoneMap.Source != MapSource.Unresolved)
                    {
                        return zoneMap;
                    }
                }

                return _tables.ResolveBotRoles(leaf.BotRoles, taskId, leaf.ConditionId, preferredDbMapId);

            default:
                return ObjectiveMapTables.Unresolved();
        }
    }

    internal static bool IsFindOrHandInConditionType(string type)
    {
        return type.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("handOverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("HandOverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool HasTaskItemOnlyRequirement(TaskIndexObjectiveLeafDto leaf)
    {
        if (leaf.RequiredItems is null || leaf.RequiredItems.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < leaf.RequiredItems.Count; i++)
        {
            if (leaf.RequiredItems[i]?.IsTaskItem == true)
            {
                return true;
            }
        }

        return false;
    }

    private static string? TryGetFirstTaskItemTpl(TaskIndexObjectiveLeafDto leaf)
    {
        if (leaf.RequiredItems is null || leaf.RequiredItems.Count == 0)
        {
            return null;
        }

        for (var i = 0; i < leaf.RequiredItems.Count; i++)
        {
            var r = leaf.RequiredItems[i];
            if (r?.IsTaskItem == true && r.TargetItemTpls is { Count: > 0 })
            {
                return r.TargetItemTpls[0];
            }
        }

        return null;
    }

    private static string? TryGetSingleCanonicalMapId(string? locationIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(locationIdOrAlias))
        {
            return null;
        }

        var token = locationIdOrAlias.Trim();
        if (token.Length == 0 ||
            token.Equals("any", StringComparison.OrdinalIgnoreCase) ||
            token.Contains(',') ||
            SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(token))
        {
            return null;
        }

        return MapIdentityRegistry.TryResolveCanonicalId(token);
    }

    private MapRefDto? ResolveFromLocationIdHint(string? locationIdOrAlias, MapSource singleSource)
    {
        if (string.IsNullOrWhiteSpace(locationIdOrAlias))
        {
            return null;
        }

        var token = locationIdOrAlias.Trim();
        if (token.Length == 0)
        {
            return null;
        }

        if (string.Equals(token, "any", StringComparison.OrdinalIgnoreCase))
        {
            return ObjectiveMapTables.AnyLocation();
        }

        if (token.Contains(','))
        {
            var canonicalIds = new List<string>();

            foreach (var raw in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(raw))
                {
                    continue;
                }

                var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                if (string.IsNullOrWhiteSpace(c))
                {
                    return null;
                }

                if (!canonicalIds.Contains(c, StringComparer.OrdinalIgnoreCase))
                {
                    canonicalIds.Add(c);
                }
            }

            if (canonicalIds.Count == 0)
            {
                return null;
            }

            if (canonicalIds.Count == 1)
            {
                var only = canonicalIds[0];
                return new MapRefDto(Id: only, Name: _mapLocale.GetDisplayName(only), Source: singleSource);
            }

            var names = canonicalIds
                .Select(id => _mapLocale.GetDisplayName(id) ?? id)
                .ToList();

            return new MapRefDto(
                Id: null,
                Name: null,
                Source: MapSource.MultipleMaps,
                Ids: canonicalIds,
                Names: names);
        }

        var canonicalSingle = MapIdentityRegistry.TryResolveCanonicalId(token);
        if (string.IsNullOrWhiteSpace(canonicalSingle))
        {
            return null;
        }

        return new MapRefDto(Id: canonicalSingle, Name: _mapLocale.GetDisplayName(canonicalSingle), Source: singleSource);
    }
}
