using System;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Determines the synthetic or concrete map reference for an objective leaf based on its <c>conditionType</c>
/// and a small set of well-known parameters (zoneId/target/locationId/exitName).
/// </summary>
[Injectable]
public sealed class ObjectiveMapAssigner
{
    private readonly ObjectiveMapTables _tables;
    private readonly MapLocaleResolver _mapLocale;

    /// <summary>Creates a map assigner backed by zone and exit lookup tables.</summary>
    public ObjectiveMapAssigner(ObjectiveMapTables tables, MapLocaleResolver mapLocale)
    {
        _tables = tables;
        _mapLocale = mapLocale;
    }

    public MapRefDto ResolveMap(QuestIndexObjectiveLeafDto leaf)
    {
        var type = (leaf.ConditionType ?? string.Empty).Trim();

        // Arena condition types: the known ones are ArenaGameMode, ArenaMatchPlace, ArenaPlayerInTeamPlace,
        // but any condition prefixed by "Arena" should be grouped under the Arena synthetic map.
        if (type.StartsWith("Arena", StringComparison.OrdinalIgnoreCase))
        {
            return ObjectiveMapTables.Arena();
        }

        // Top-level AvailableForFinish condition types
        MapRefDto resolved;
        switch (type)
        {
            case "FindItem":
            case "LaunchFlare":
            case "Shots":
            case "shots":
            case "UnderArtilleryFire":
            case "GlobalVariableValue":
            case "HealthBuff":
                resolved = ObjectiveMapTables.AnyLocation();
                break;

            case "Skill":
            case "WeaponAssembly":
            case "TraderLoyalty":
            case "SellItemToTrader":
            case "Equipment":
            case "HealthEffect":
            case "Quest":
            case "TraderStanding":
            case "HandoverItem":
            case "handOverItem":
            case "HandOverItem":
            case "HideoutArea":
                resolved = type.Equals("HideoutArea", StringComparison.OrdinalIgnoreCase)
                    ? ObjectiveMapTables.Hideout()
                    : ObjectiveMapTables.NoMap();
                break;

            case "LeaveItemAtLocation":
            case "PlaceBeacon":
            case "PlaceItem":
            case "LeaveItemAtLocationCondition":
                // zoneId => place-item zone table
                resolved = _tables.ResolvePlaceItemZoneId(leaf.ZoneId);
                break;

            case "CounterCreator":
                // Container type; should not normally be a leaf
                resolved = ObjectiveMapTables.Unresolved();
                break;

            default:
                resolved = ObjectiveMapTables.Unresolved();
                break;
        }

        // Sub-conditions (these appear under CounterCreator.counter.conditions[])
        if (resolved.Source == MapSource.Unresolved)
        {
            switch (type)
            {
                case "VisitPlace":
                    // target => visit zone table
                    resolved = _tables.ResolveVisitZoneId(leaf.Target);
                    break;

                case "InZone":
                case "ConditionInZone":
                    // InZone.zoneIds[] => InZone table
                    // ConditionFlattener tokenizes zoneIds into leaf.ZoneId; preserve that.
                    resolved = _tables.ResolveInZoneZoneId(leaf.ZoneId);
                    break;

                case "ExitName":
                    {
                        var preferred = ResolveFromLocationIdHint(leaf.LocationId)?.Id;
                        resolved = _tables.ResolveExfilId(leaf.ExitName ?? leaf.Target, preferred);
                        break;
                    }

                case "ExitStatus":
                    // Do not infer from objective text.
                    // ExitStatus is frequently paired with other CounterCreator siblings that provide a deterministic
                    // location scope (ExitName, InZone/VisitPlace, Location).
                    // Prefer those explicit hints when present.
                    if (!string.IsNullOrWhiteSpace(leaf.ExitName))
                    {
                        var preferred = ResolveFromLocationIdHint(leaf.LocationId)?.Id;
                        resolved = _tables.ResolveExfilId(leaf.ExitName, preferred);
                        break;
                    }

                    if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
                    {
                        resolved = _tables.ResolveInZoneZoneId(leaf.ZoneId);
                        break;
                    }

                    // If the condition carries a location target, use it. Otherwise, map should come from
                    // CounterCreator Location (leaf.LocationId inheritance), or (second-pass) ExitName pairing / sibling inference.
                    resolved = ResolveFromLocationIdHint(leaf.Target) ?? ObjectiveMapTables.Unresolved();
                    break;

                case "Location":
                    // target contains short location name (e.g. factory4_night)
                    resolved = ResolveFromLocationIdHint(leaf.Target) ?? ObjectiveMapTables.Unresolved();
                    break;

                case "Kills":
                    // Do not infer from objective text.
                    // Map should come from CounterCreator Location (leaf.LocationId inheritance).
                    resolved = ObjectiveMapTables.AnyLocation();
                    break;
            }
        }

        // CounterCreator Location condition inheritance (ConditionFlattener fills LocationId on sibling leaves).
        // If a leaf is unresolved OR AnyLocation and we have a locationId hint, allow it to resolve any condition type.
        if ((resolved.Source == MapSource.Unresolved ||
             string.Equals(resolved.Id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(leaf.LocationId))
        {
            var inherited = ResolveFromLocationIdHint(leaf.LocationId);
            if (inherited is not null)
            {
                resolved = inherited with { Source = MapSource.LocationId };
            }
        }

        return resolved;
    }

    private MapRefDto? ResolveFromLocationIdHint(string? locationIdOrAlias)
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

        // Comma-delimited hints (e.g. Location.target: ["Sandbox_high","Sandbox"]).
        // Only resolve when all tokens collapse to the same canonical id (deterministic).
        if (token.Contains(","))
        {
            string? canonical = null;

            foreach (var raw in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                if (string.IsNullOrWhiteSpace(c))
                {
                    return null;
                }

                if (canonical is null)
                {
                    canonical = c;
                    continue;
                }

                if (!string.Equals(canonical, c, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }

            if (string.IsNullOrWhiteSpace(canonical))
            {
                return null;
            }

            return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.Alias);
        }

        var canonicalSingle = MapIdentityRegistry.TryResolveCanonicalId(token);
        if (string.IsNullOrWhiteSpace(canonicalSingle))
        {
            return null;
        }

        return new MapRefDto(Id: canonicalSingle, Name: _mapLocale.GetDisplayName(canonicalSingle), Source: MapSource.Alias);
    }
}
