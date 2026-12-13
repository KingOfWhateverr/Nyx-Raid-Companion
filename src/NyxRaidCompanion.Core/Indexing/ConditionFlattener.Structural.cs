using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    private static string? TryBuildSyntheticObjectiveText(string nodeType, JsonElement node, LocationHints effectiveHints)
    {
        if (string.IsNullOrWhiteSpace(nodeType) || node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (nodeType.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            var traderId = (effectiveHints.Target ?? TryGetString(node, "target"))?.Trim();
            var compare = TryGetString(node, "compareMethod")?.Trim();

            double? value = TryGetDouble(node, "value");
            if (!value.HasValue && TryGetInt(node, "value") is int iv)
            {
                value = iv;
            }

            static string PrettyCompare(string? raw)
            {
                return raw switch
                {
                    "<" => "drops below",
                    "<=" => "drops to or below",
                    ">" => "exceeds",
                    ">=" => "reaches or exceeds",
                    "==" => "equals",
                    "!=" => "does not equal",
                    _ => raw ?? "compares"
                };
            }

            var traderPart = !string.IsNullOrWhiteSpace(traderId) ? traderId : "(Unknown trader)";
            var comparePart = PrettyCompare(compare);
            var valuePart = value.HasValue ? value.Value.ToString("0.00", CultureInfo.InvariantCulture) : "(Unknown)";

            return $"{traderPart} reputation {comparePart} {valuePart}";
        }

        if (nodeType.Equals("CounterCreator", StringComparison.OrdinalIgnoreCase))
        {
            if (node.TryGetProperty("counter", out var counter) && counter.ValueKind == JsonValueKind.Object)
            {
                var name = TryGetString(counter, "name")?.Trim();
                var id = TryGetString(counter, "id")?.Trim();

                if (!string.IsNullOrWhiteSpace(name))
                {
                    return $"Counter: {name}";
                }

                if (!string.IsNullOrWhiteSpace(id))
                {
                    return $"Counter: {id}";
                }
            }

            return "Counter-based failure condition";
        }

        if (IsPlantItemConditionType(nodeType))
        {
            var zoneId = (effectiveHints.ZoneId ?? TryGetString(node, "zoneId"))?.Trim();
            var target = (effectiveHints.Target ?? TryGetString(node, "target"))?.Trim();
            var plantTime = TryGetDouble(node, "plantTime");

            var itemPart = !string.IsNullOrWhiteSpace(target) ? target : "(Unknown item)";
            var zonePart = !string.IsNullOrWhiteSpace(zoneId) ? zoneId : "(Unknown zone)";
            var timePart = plantTime.HasValue && plantTime.Value > 0 ? $" (plant {plantTime.Value.ToString("0.##", CultureInfo.InvariantCulture)}s)" : string.Empty;

            return $"Leave {itemPart} at {zonePart}{timePart}";
        }

        return null;
    }

    private static void TrackUnknown(string conditionType, IDictionary<string, int> unknownConditionTypesOut)
    {
        if (TaskConditionTypes.Known.Contains(conditionType))
        {
            return;
        }

        if (unknownConditionTypesOut.TryGetValue(conditionType, out var current))
        {
            unknownConditionTypesOut[conditionType] = current + 1;
            return;
        }

        unknownConditionTypesOut[conditionType] = 1;
    }

    private static IEnumerable<JsonElement> EnumerateChildConditionObjects(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (node.TryGetProperty("counter", out var counter) && counter.ValueKind == JsonValueKind.Object)
        {
            if (counter.TryGetProperty("conditions", out var counterConditions) && counterConditions.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in counterConditions.EnumerateArray())
                {
                    if (LooksLikeConditionObject(child))
                    {
                        yield return child;
                    }
                }
            }
        }

        if (node.TryGetProperty("conditions", out var conditions) && conditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in conditions.EnumerateArray())
            {
                if (LooksLikeConditionObject(child))
                {
                    yield return child;
                }
            }
        }
    }

    private static bool LooksLikeConditionObject(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (obj.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
        {
            return true;
        }

        return obj.TryGetProperty("ConditionType", out ct) && ct.ValueKind == JsonValueKind.String;
    }

    private static IReadOnlyList<string>? ExtractBotRoles(JsonElement obj)
    {
        if (!obj.TryGetProperty("savageRole", out var savageRole))
        {
            return null;
        }

        if (savageRole.ValueKind == JsonValueKind.String)
        {
            var v = savageRole.GetString();
            return string.IsNullOrWhiteSpace(v) ? null : new[] { v.Trim() };
        }

        if (savageRole.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var el in savageRole.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var v = el.GetString();
                if (!string.IsNullOrWhiteSpace(v))
                {
                    list.Add(v.Trim());
                }
            }

            return list.Count == 0 ? null : list;
        }

        return null;
    }

    static (string? ZoneId, string? LocationId, string? Target, string? ExitName) ExtractLocationHints(JsonElement obj)
    {
        var zoneId =
            TryGetString(obj, "zoneId") ??
            TryGetString(obj, "zoneID") ??
            TryGetStringList(obj, "zoneIds") ??
            TryGetStringList(obj, "zoneIDs") ??
            TryGetStringList(obj, "zones") ??
            TryGetString(obj, "zone") ??
            TryGetString(obj, "zoneName");

        var locationId =
            TryGetString(obj, "locationId") ??
            TryGetString(obj, "locationID") ??
            TryGetStringList(obj, "locationIds") ??
            TryGetStringList(obj, "locationIDs") ??
            TryGetStringList(obj, "locations") ??
            TryGetStringList(obj, "maps") ??
            TryGetString(obj, "map") ??
            TryGetString(obj, "mapId") ??
            TryGetString(obj, "mapID") ??
            TryGetString(obj, "location") ??
            TryGetString(obj, "locationName");

        var target =
            TryGetStringList(obj, "target") ??
            TryGetStringList(obj, "targets") ??
            TryGetStringList(obj, "targetLocation") ??
            TryGetStringList(obj, "targetLocations") ??
            TryGetStringList(obj, "targetMap") ??
            TryGetStringList(obj, "targetMaps") ??
            TryGetStringList(obj, "mapTarget") ??
            TryGetStringList(obj, "mapTargets") ??
            TryGetString(obj, "target") ??
            TryGetString(obj, "Target") ??
            TryGetString(obj, "targetLocation") ??
            TryGetString(obj, "targetMap") ??
            TryGetString(obj, "mapTarget");

        var exitName =
            TryGetString(obj, "exitName") ??
            TryGetString(obj, "ExitName");

        return (zoneId, locationId, target, exitName);
    }

    private static IReadOnlyList<string> ExtractVisibilityConditionTargets(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<string>();
        }

        if (!obj.TryGetProperty("visibilityConditions", out var visibilityConditions) || visibilityConditions.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var targets = new List<string>();
        foreach (var entry in visibilityConditions.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var conditionType = TryGetString(entry, "conditionType");
            if (conditionType is null || !conditionType.Equals("CompleteCondition", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = TryGetString(entry, "target");
            if (!string.IsNullOrWhiteSpace(target))
            {
                targets.Add(target.Trim());
            }
        }

        return targets.Count == 0 ? Array.Empty<string>() : targets;
    }
}
