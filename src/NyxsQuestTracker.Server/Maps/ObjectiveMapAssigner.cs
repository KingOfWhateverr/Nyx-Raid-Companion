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
        var hasQuestItemOnlyRequirement = HasQuestItemOnlyRequirement(leaf);
        var leafQuestId = TryExtractQuestIdFromObjectiveId(leaf.ObjectiveId);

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
                // Quest-item retrieval objectives can carry a synthetic zone token (item tpl) in ZoneId.
                // When present, resolve via the quest-zones catalog so the objective remains Unresolved until curated.
                resolved = !string.IsNullOrWhiteSpace(leaf.ZoneId)
                    ? _tables.ResolvePlaceItemZoneId(leaf.ZoneId, leafQuestId, leaf.ObjectiveId)
                    : ObjectiveMapTables.AnyLocation();
                break;

            case "LaunchFlare":
            case "Shots":
            case "shots":
            case "UnderArtilleryFire":
            case "GlobalVariableValue":
            case "HealthBuff":
            case "HealthEffect":
                resolved = ObjectiveMapTables.AnyLocation();
                break;

            case "Skill":
            case "WeaponAssembly":
            case "TraderLoyalty":
            case "SellItemToTrader":
            case "Equipment":
            case "Quest":
            case "TraderStanding":
            case "HandoverItem":
            case "handOverItem":
            case "HandOverItem":
            case "CollectItem":
            case "ItemHandover":
            case "ItemDelivery":
                // Quest-item handover objectives can carry a synthetic zone token (item tpl) in ZoneId.
                // When present, resolve via the quest-zones catalog so the objective remains Unresolved until curated.
                resolved = !string.IsNullOrWhiteSpace(leaf.ZoneId)
                    ? _tables.ResolvePlaceItemZoneId(leaf.ZoneId, leafQuestId, leaf.ObjectiveId)
                    : ObjectiveMapTables.NoMap();
                break;

            case "HideoutArea":
                resolved = ObjectiveMapTables.Hideout();
                break;

            case "LeaveItemAtLocation":
            case "PlaceBeacon":
            case "PlaceItem":
            case "LeaveItemAtLocationCondition":
                // Place-style conditions may carry token in ZoneId or Target depending on source shape.
                var placeToken = !string.IsNullOrWhiteSpace(leaf.ZoneId) ? leaf.ZoneId : leaf.Target;
                resolved = _tables.ResolvePlaceItemZoneId(placeToken, leafQuestId, leaf.ObjectiveId);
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
                        var preferred = ResolveFromLocationIdHint(leaf, leaf.LocationId)?.Id;
                        resolved = _tables.ResolveExfilId(leaf.ExitName ?? leaf.Target, preferred);
                        break;
                    }

                case "ExitStatus":
                    // Do not infer from objective text for general extract objectives.
                    // ExitStatus is frequently paired with other CounterCreator siblings that provide a deterministic
                    // location scope (ExitName, InZone/VisitPlace, Location).
                    // Prefer those explicit hints when present.
                    if (!string.IsNullOrWhiteSpace(leaf.ExitName))
                    {
                        var preferred = ResolveFromLocationIdHint(leaf, leaf.LocationId)?.Id;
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
                    resolved = ResolveFromLocationIdHint(leaf, leaf.Target) ?? ObjectiveMapTables.Unresolved();
                    break;

                case "Location":
                    // target contains short location name (e.g. factory4_night)
                    resolved = ResolveFromLocationIdHint(leaf, leaf.Target) ?? ObjectiveMapTables.Unresolved();
                    break;

                case "Kills":
                    // Do not infer from objective text.
                    // CounterCreator often pairs Kills with an InZone sibling that carries the real location scope.
                    // ConditionFlattener preserves that zone token on the CounterCreator leaf (leaf.ZoneId).
                    // Prefer deterministic zone-based resolution when available, otherwise fall back to Any Location
                    // and allow the LocationId inheritance pass below to refine it.
                    resolved = !string.IsNullOrWhiteSpace(leaf.ZoneId)
                        ? _tables.ResolveInZoneZoneId(leaf.ZoneId)
                        : ObjectiveMapTables.AnyLocation();
                    break;
            }
        }

        // CounterCreator Location condition inheritance (ConditionFlattener fills LocationId on sibling leaves).
        // If a leaf is unresolved OR AnyLocation and we have a locationId hint, allow it to resolve any condition type.
        // Exception: quest-item-only Find/Handover leaves intentionally stay unresolved when their synthetic
        // zone token is not curated yet; inheriting quest-level locationId would incorrectly pin them to the
        // parent quest map.
        var isQuestItemFindOrHandIn = hasQuestItemOnlyRequirement && IsFindOrHandInConditionType(type);
        if ((resolved.Source == MapSource.Unresolved ||
             string.Equals(resolved.Id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) &&
            !isQuestItemFindOrHandIn &&
            !string.IsNullOrWhiteSpace(leaf.LocationId))
        {
            var inherited = ResolveFromLocationIdHint(leaf, leaf.LocationId);
            if (inherited is not null)
            {
                resolved = inherited.Source == MapSource.MultipleMaps
                    ? inherited
                    : inherited with { Source = MapSource.LocationId };
            }
        }

        return resolved;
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

    private static bool IsFindOrHandInConditionType(string type)
    {
        return type.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("handOverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("HandOverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasQuestItemOnlyRequirement(QuestIndexObjectiveLeafDto leaf)
    {
        if (leaf.RequiredItems is null || leaf.RequiredItems.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < leaf.RequiredItems.Count; i++)
        {
            if (leaf.RequiredItems[i]?.IsQuestItem == true)
            {
                return true;
            }
        }

        return false;
    }

    private MapRefDto? ResolveFromLocationIdHint(QuestIndexObjectiveLeafDto leaf, string? locationIdOrAlias)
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

        // EFT uses the literal token "any" for map-less / mixed-map conditions.
        // Treat it as a first-class "Any Location" marker, not an unresolved alias.
        if (string.Equals(token, "any", StringComparison.OrdinalIgnoreCase))
        {
            return ObjectiveMapTables.AnyLocation();
        }

        // Comma-delimited hints (e.g. Location.target: ["Sandbox_high","Sandbox"]).
        // If all tokens collapse to the same canonical id, return that single map.
        // If multiple canonical maps are present, return MultipleMaps (unless this is a transit objective,
        // in which case we prefer to map to the originating map).
        if (token.Contains(","))
        {
            var canonicalIds = new System.Collections.Generic.List<string>();

            foreach (var raw in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                if (string.IsNullOrWhiteSpace(c))
                {
                    return null;
                }

                if (canonicalIds.Count == 0)
                {
                    canonicalIds.Add(c);
                    continue;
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
                return new MapRefDto(Id: only, Name: _mapLocale.GetDisplayName(only), Source: MapSource.Alias);
            }

            // Multiple maps: return a deterministic list of candidates.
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

        return new MapRefDto(Id: canonicalSingle, Name: _mapLocale.GetDisplayName(canonicalSingle), Source: MapSource.Alias);
    }

    // No locale/objective-text based resolution.
}
