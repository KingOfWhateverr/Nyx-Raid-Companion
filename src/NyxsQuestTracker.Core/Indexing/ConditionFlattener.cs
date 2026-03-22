using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Flattens quest condition trees into leaf rows.
/// <para>
/// The quest DB is treated as authoritative. If required invariants are violated (e.g., missing
/// condition id / conditionType), this flattener throws a <see cref="QuestDataBoundsException"/>.
/// </para>
/// </summary>
public static class ConditionFlattener
{
    private readonly record struct LocationHints(string? ZoneId, string? LocationId, string? Target, string? ExitName)
    {
        public static readonly LocationHints Empty = new(null, null, null, null);

        public static LocationHints FromTuple((string? ZoneId, string? LocationId, string? Target, string? ExitName) t) => new(t.ZoneId, t.LocationId, t.Target, t.ExitName);

        public LocationHints Merge(LocationHints overrideHints)
        {
            // Prefer non-empty overrides; otherwise keep existing.
            static string? Pick(string? current, string? ov)
            {
                return string.IsNullOrWhiteSpace(ov) ? current : ov;
            }

            return new LocationHints(
                ZoneId: Pick(ZoneId, overrideHints.ZoneId),
                LocationId: Pick(LocationId, overrideHints.LocationId),
                Target: Pick(Target, overrideHints.Target),
                ExitName: Pick(ExitName, overrideHints.ExitName)
            );
        }

        public LocationHints MergeFillOnly(LocationHints fillHints)
        {
            // Prefer existing non-empty values; only fill missing fields.
            static string? Pick(string? current, string? fill)
            {
                return string.IsNullOrWhiteSpace(current) ? fill : current;
            }

            return new LocationHints(
                ZoneId: Pick(ZoneId, fillHints.ZoneId),
                LocationId: Pick(LocationId, fillHints.LocationId),
                Target: Pick(Target, fillHints.Target),
                ExitName: Pick(ExitName, fillHints.ExitName)
            );
        }
    }

    /// <summary>
    /// Converts the quest's <c>AvailableForFinish</c> conditions into objective roots and leaf rows.
    /// </summary>
    /// <param name="availableForFinishRoots">Serialized root conditions (each element is one objective root).</param>
    /// <param name="unknownConditionTypesOut">A dictionary that will be incremented for unknown condition types.</param>
    /// <param name="diagnosticsSink">
    /// Optional sink that will observe every condition node the flattener visits.
    /// Used by debug endpoints to report condition type "shapes".
    /// </param>
    public static IReadOnlyList<QuestIndexObjectiveDto> BuildObjectives(
        IReadOnlyList<JsonElement> availableForFinishRoots,
        IDictionary<string, int> unknownConditionTypesOut,
        IConditionDiagnosticsSink? diagnosticsSink = null)
    {
        if (availableForFinishRoots.Count == 0)
        {
            return Array.Empty<QuestIndexObjectiveDto>();
        }

        var objectives = new List<QuestIndexObjectiveDto>(availableForFinishRoots.Count);

        for (var i = 0; i < availableForFinishRoots.Count; i++)
        {
            var root = availableForFinishRoots[i];
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new QuestDataBoundsException(
                    message: "Quest objective root is not a JSON object.",
                    conditionType: null,
                    path: i.ToString(CultureInfo.InvariantCulture),
                    rawJsonExcerpt: root.GetRawText());
            }

            var rootType = TryGetString(root, "conditionType");
            if (string.IsNullOrWhiteSpace(rootType))
            {
                throw new QuestDataBoundsException(
                    message: "Quest objective root is missing required 'conditionType'.",
                    conditionType: null,
                    path: i.ToString(CultureInfo.InvariantCulture),
                    rawJsonExcerpt: root.GetRawText());
            }

            // Root condition id must exist (no placeholders/synthesis).
            var rootResolved = ConditionIdResolver.Resolve(root, rootType);
            var rootId = rootResolved.ConditionId;

            // Track unknown at the root level too (useful for wrapper nodes like CounterCreator).
            TrackUnknown(rootType, unknownConditionTypesOut);

            diagnosticsSink?.Observe(root, rootType);

            var leaves = new List<QuestIndexObjectiveLeafDto>();
            Walk(root, rootId, path: i.ToString(CultureInfo.InvariantCulture), depth: 0, inheritedHints: LocationHints.Empty, leaves, unknownConditionTypesOut, diagnosticsSink);

            if (leaves.Count == 0)
            {
                // Some modded/root-only condition shapes can legitimately produce no completion leaves.
                // We still emit an empty objective so downstream indexing and UI remain stable.
                // The index builder is responsible for warning about these empty roots.
                objectives.Add(new QuestIndexObjectiveDto(
                    RootConditionId: rootId,
                    RootConditionType: rootType,
                    Leaves: Array.Empty<QuestIndexObjectiveLeafDto>()
                ));

                continue;
            }

            objectives.Add(new QuestIndexObjectiveDto(
                RootConditionId: rootId,
                RootConditionType: rootType,
                Leaves: leaves
            ));
        }

        return objectives;
    }

    private static void Walk(
        JsonElement node,
        string rootId,
        string path,
        int depth,
        LocationHints inheritedHints,
        List<QuestIndexObjectiveLeafDto> leaves,
        IDictionary<string, int> unknownConditionTypesOut,
        IConditionDiagnosticsSink? diagnosticsSink)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new QuestDataBoundsException(
                message: "Quest condition node is not a JSON object.",
                conditionType: null,
                path: path,
                rawJsonExcerpt: node.GetRawText());
        }

        var nodeType = TryGetString(node, "conditionType");
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            throw new QuestDataBoundsException(
                message: "Quest condition node is missing required 'conditionType'.",
                conditionType: null,
                path: path,
                rawJsonExcerpt: node.GetRawText());
        }
        var resolved = ConditionIdResolver.Resolve(node, nodeType);
        var nodeId = resolved.ConditionId;

        var conditionIndex = TryGetInt(node, "index");
        var parentId = TryGetString(node, "parentId");
        var visibilityConditionTargets = ExtractVisibilityConditionTargets(node);

        TrackUnknown(nodeType, unknownConditionTypesOut);

        diagnosticsSink?.Observe(node, nodeType);
        var nodeHints = LocationHints.FromTuple(ExtractLocationHints(node));
        var effectiveHints = inheritedHints.Merge(nodeHints);

        var children = EnumerateChildConditionObjects(node).ToList();
        if (children.Count == 0)
        {
            var requiredCount = ExtractRequiredCount(node, nodeType);
            var requiredItems = ExtractItemRequirements(node, nodeType);

            // Best-effort synthetic text for condition shapes that often lack locale strings
            // (especially fail conditions like TraderStanding).
            var syntheticText = TryBuildSyntheticObjectiveText(nodeType, node, effectiveHints);
            leaves.Add(new QuestIndexObjectiveLeafDto(
                ObjectiveId: nodeId,
                ConditionId: nodeId,
                ConditionGuid: null,
                MissingConditionGuid: true,
                ConditionType: nodeType,
                ObjectiveLocaleKey: null,
                Depth: depth,
                Path: path,
                ZoneId: effectiveHints.ZoneId,
                LocationId: effectiveHints.LocationId,
                Target: effectiveHints.Target,
                ExitName: effectiveHints.ExitName,
                BotRoles: nodeType.Equals("Kills", StringComparison.OrdinalIgnoreCase) ? ExtractBotRoles(node) : null,
                ObjectiveText: syntheticText,
                RequiredCount: requiredCount,
                RequiredItems: requiredItems,
                Map: new MapRefDto(Id: null, Name: null, Source: MapSource.Unresolved),
                ConditionIndex: conditionIndex,
                ParentId: parentId,
                VisibilityConditionTargets: visibilityConditionTargets
            ));
            return;
        }

        // Special-case: CounterCreator is a completion objective container (counter.conditions[])
        // that often carries structural fields like parentId/index on the CounterCreator node itself.
        // If we emit leaves only for its child conditions (e.g. VisitPlace), we lose that structure,
        // breaking parentId-based nesting (and downstream optionality rendering).
        //
        // Therefore, treat the CounterCreator node as the leaf objective, and mine its children only
        // for additional location hints (plus the sibling Location helper described below).
        if (nodeType.Equals("CounterCreator", StringComparison.OrdinalIgnoreCase))
        {
            var siblingLocationFill = LocationHints.Empty;
            for (var c = 0; c < children.Count; c++)
            {
                var ct = TryGetString(children[c], "conditionType");
                if (ct is not null && ct.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    var (_, _, target, _) = ExtractLocationHints(children[c]);
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        siblingLocationFill = new LocationHints(ZoneId: null, LocationId: target.Trim(), Target: null, ExitName: null);
                    }

                    break;
                }
            }

            // CounterCreator child conditions often include ExitName/InZone siblings that carry the
            // real location hints for an ExitStatus primary condition. Preserve those hints on the
            // CounterCreator leaf so downstream map resolution can remain deterministic.
            var siblingChildHintFill = LocationHints.Empty;
            for (var c = 0; c < children.Count; c++)
            {
                var ct = TryGetString(children[c], "conditionType");
                if (ct is not null && ct.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var (z, _, _, ex) = ExtractLocationHints(children[c]);

                if (string.IsNullOrWhiteSpace(siblingChildHintFill.ZoneId) && !string.IsNullOrWhiteSpace(z))
                {
                    siblingChildHintFill = siblingChildHintFill with { ZoneId = z.Trim() };
                }

                if (string.IsNullOrWhiteSpace(siblingChildHintFill.ExitName) && !string.IsNullOrWhiteSpace(ex))
                {
                    siblingChildHintFill = siblingChildHintFill with { ExitName = ex.Trim() };
                }

                if (!string.IsNullOrWhiteSpace(siblingChildHintFill.ZoneId) && !string.IsNullOrWhiteSpace(siblingChildHintFill.ExitName))
                {
                    break;
                }
            }



            IReadOnlyList<string>? botRolesFill = null;
            for (var c = 0; c < children.Count; c++)
            {
                var ct = TryGetString(children[c], "conditionType");
                if (ct is null || !ct.Equals("Kills", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                botRolesFill = ExtractBotRoles(children[c]);
                break;
            }

            var childHintFill = LocationHints.Empty;
            string? primaryChildType = null;
            var primaryChildIndex = -1;
            for (var c = 0; c < children.Count; c++)
            {
                var ct = TryGetString(children[c], "conditionType");
                if (ct is null || ct.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // CounterCreator bundles often express a spatial gameplay objective with one or more
                // modifier/filter siblings. Example: an Equipment child followed by a Kills child and a
                // Location child should still classify as a kill objective on that map, not as a synthetic
                // Equipment objective. Prefer Kills when present; otherwise preserve the first non-Location child.
                if (primaryChildIndex < 0)
                {
                    primaryChildIndex = c;
                    primaryChildType = ct;
                    childHintFill = LocationHints.FromTuple(ExtractLocationHints(children[c]));
                }

                if (ct.Equals("Kills", StringComparison.OrdinalIgnoreCase))
                {
                    primaryChildIndex = c;
                    primaryChildType = ct;
                    childHintFill = LocationHints.FromTuple(ExtractLocationHints(children[c]));
                    break;
                }
            }

            var requiredCount = ExtractRequiredCount(node, primaryChildType ?? nodeType);
            var requiredItems = ExtractItemRequirements(node, nodeType);
            var effectiveHintsForLeaf = effectiveHints
                .MergeFillOnly(siblingLocationFill)
                .MergeFillOnly(siblingChildHintFill)
                .MergeFillOnly(childHintFill);

            // Best-effort synthetic label for CounterCreator roots (often used for raid-outcome fail rules).
            var syntheticText = TryBuildSyntheticObjectiveText(nodeType, node, effectiveHintsForLeaf);

            leaves.Add(new QuestIndexObjectiveLeafDto(
                ObjectiveId: nodeId,
                ConditionId: nodeId,
                ConditionGuid: null,
                MissingConditionGuid: true,
                ConditionType: primaryChildType ?? nodeType,
                ObjectiveLocaleKey: null,
                Depth: depth,
                Path: path,
                ZoneId: effectiveHintsForLeaf.ZoneId,
                LocationId: effectiveHintsForLeaf.LocationId,
                Target: effectiveHintsForLeaf.Target,
                ExitName: effectiveHintsForLeaf.ExitName,
                BotRoles: botRolesFill,
                ObjectiveText: syntheticText,
                RequiredCount: requiredCount,
                RequiredItems: requiredItems,
                Map: new MapRefDto(Id: null, Name: null, Source: MapSource.Unresolved),
                ConditionIndex: conditionIndex,
                ParentId: parentId,
                VisibilityConditionTargets: visibilityConditionTargets
            ));

            return;
        }

        var effectiveHintsForChildren = effectiveHints;

        for (var i = 0; i < children.Count; i++)
        {
            Walk(children[i], rootId, path: $"{path}/{i}", depth: depth + 1, inheritedHints: effectiveHintsForChildren, leaves, unknownConditionTypesOut, diagnosticsSink);
        }
    }

    private static string? TryBuildSyntheticObjectiveText(string nodeType, JsonElement node, LocationHints effectiveHints)
    {
        if (string.IsNullOrWhiteSpace(nodeType) || node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // NOTE: This is deliberately conservative. It should only fill gaps when locale text is missing.

        if (nodeType.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            var traderId = (effectiveHints.Target ?? TryGetString(node, "target"))?.Trim();
            var compare = TryGetString(node, "compareMethod")?.Trim();

            // Values are sometimes integers and sometimes floating point.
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
            // CounterCreator stores counter metadata under "counter" in most SPT datasets.
            // This is a short label only; full semantics depend on the nested conditions.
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

        if (nodeType.Equals("LeaveItemAtLocation", StringComparison.OrdinalIgnoreCase))
        {
            var zoneId = (effectiveHints.ZoneId ?? TryGetString(node, "zoneId"))?.Trim();
            var target = (effectiveHints.Target ?? TryGetString(node, "target"))?.Trim();
            var plantTime = TryGetInt(node, "plantTime");

            var itemPart = !string.IsNullOrWhiteSpace(target) ? target : "(Unknown item)";
            var zonePart = !string.IsNullOrWhiteSpace(zoneId) ? zoneId : "(Unknown zone)";
            var timePart = plantTime.HasValue && plantTime.Value > 0 ? $" (plant {plantTime.Value}s)" : string.Empty;

            return $"Leave {itemPart} at {zonePart}{timePart}";
        }

        return null;
    }

    /// <summary>
    /// Enumerate child condition objects for a node using the fixed quest schema containers.
    /// </summary>
    private static IEnumerable<JsonElement> EnumerateChildConditionObjects(JsonElement node)
    {
        // The quest schema is fixed. Child conditions only appear in specific containers.
        // We intentionally avoid generic deep-scans across all properties because that
        // inflates leaf counts and accidentally includes non-completion structures
        // (e.g., visibilityConditions).
        if (node.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        // 1) CounterCreator: counter.conditions[]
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

        // 2) Group nodes: conditions[]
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

        // Prefer canonical EFT key.
        if (obj.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
        {
            return true;
        }

        // Some serializers / variants may use pascal-case.
        return obj.TryGetProperty("ConditionType", out ct) && ct.ValueKind == JsonValueKind.String;
    }

    private
    static IReadOnlyList<string>? ExtractBotRoles(JsonElement obj)
    {
        // Kill conditions express the target bot roles in savageRole (string or array of strings).
        // When absent or empty, treat as "generic" and return null (caller should fall back to Any Location).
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
        // These keys vary across condition types/mods; capture what we can without failing.
        var zoneId =
            TryGetString(obj, "zoneId") ??
            TryGetString(obj, "zoneID") ??
            // Common EFT keys.
            TryGetStringList(obj, "zoneIds") ??
            TryGetStringList(obj, "zoneIDs") ??
            TryGetStringList(obj, "zones") ??
            TryGetString(obj, "zone") ??
            TryGetString(obj, "zoneName");

        var locationId =
            TryGetString(obj, "locationId") ??
            TryGetString(obj, "locationID") ??
            // Common EFT keys.
            TryGetStringList(obj, "locationIds") ??
            TryGetStringList(obj, "locationIDs") ??
            TryGetStringList(obj, "locations") ??
            TryGetStringList(obj, "maps") ??
            TryGetString(obj, "map") ??
            TryGetString(obj, "mapId") ??
            TryGetString(obj, "mapID") ??
            TryGetString(obj, "location") ??
            TryGetString(obj, "locationName");

        // NOTE: For some condition types (notably Location), the canonical EFT schema uses a *multi-value*
        // array in "target" (e.g. ["laboratory","bigmap",...]).
        // TryGetString() would incorrectly collapse arrays to the *first* element (via ExtractScalarString).
        // Therefore, prefer list extraction for "target" and other list-capable keys before scalar extraction.
        var target =
            // List-valued variants (preferred for multi-map allow-lists).
            TryGetStringList(obj, "target") ??
            TryGetStringList(obj, "targets") ??
            TryGetStringList(obj, "targetLocation") ??
            TryGetStringList(obj, "targetLocations") ??
            TryGetStringList(obj, "targetMap") ??
            TryGetStringList(obj, "targetMaps") ??
            TryGetStringList(obj, "mapTarget") ??
            TryGetStringList(obj, "mapTargets") ??
            // Scalar fallbacks.
            TryGetString(obj, "target") ??
            TryGetString(obj, "Target") ??
            // Some condition types use alternate keys.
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

        if (targets.Count == 0)
        {
            return Array.Empty<string>();
        }

        return targets;
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            var extracted = ExtractScalarString(value);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return extracted;
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            var extracted = ExtractScalarString(value);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return extracted;
            }
        }

        return null;
    }

    private static double? TryGetDouble(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var dv))
            {
                return dv;
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var dv))
            {
                return dv;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts a comma-delimited string for a property that may contain multiple values.
    ///
    /// This is used for keys like zoneIds/locationIds which are commonly encoded as arrays.
    /// </summary>
    private static string? TryGetStringList(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            var list = ExtractScalarStringList(value);
            if (list.Count > 0)
            {
                return string.Join(",", list);
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            var list = ExtractScalarStringList(value);
            if (list.Count > 0)
            {
                return string.Join(",", list);
            }
        }

        return null;
    }

    private static List<string> ExtractScalarStringList(JsonElement value)
    {
        var result = new List<string>();

        // Simple string -> single entry.
        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            if (!string.IsNullOrWhiteSpace(s))
            {
                result.Add(s);
            }
            return result;
        }

        // Array -> collect all scalar-ish entries.
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                // If someone embeds comma-delimited strings inside arrays, keep them as-is;
                // MapResolver is responsible for splitting on commas.
                var extracted = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    result.Add(extracted);
                }
            }
            return result;
        }

        // Wrapper object -> try common list/value/id keys.
        if (value.ValueKind == JsonValueKind.Object)
        {
            static bool TryGet(JsonElement obj, string key, out JsonElement v)
            {
                if (obj.TryGetProperty(key, out v))
                {
                    return true;
                }
                var alt = key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
                return obj.TryGetProperty(alt, out v);
            }

            if (TryGet(value, "list", out var v) ||
                TryGet(value, "items", out v) ||
                TryGet(value, "values", out v))
            {
                return ExtractScalarStringList(v);
            }

            if (TryGet(value, "value", out v) ||
                TryGet(value, "id", out v) ||
                TryGet(value, "_id", out v) ||
                TryGet(value, "name", out v))
            {
                var extracted = ExtractScalarString(v);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    result.Add(extracted);
                }
                return result;
            }
        }

        // Numbers or other: preserve as a single raw token if present.
        var fallback = ExtractScalarString(value);
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            result.Add(fallback);
        }

        return result;
    }

    /// <summary>
    /// Best-effort scalar extraction for values that may be encoded as strings, arrays, or objects.
    /// </summary>
    private static string? ExtractScalarString(JsonElement value)
    {
        // Most common representation.
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        // Some values are numbers (rare but possible for counters); preserve the raw token.
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.GetRawText();
        }

        // Some condition schemas encode ids as a single-element array (e.g., location: ["bigmap"]).
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                var extracted = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    return extracted;
                }
            }

            return null;
        }

        // Some schemas use an object wrapper (e.g., location: { id: "bigmap" }).
        if (value.ValueKind == JsonValueKind.Object)
        {
            static string? TryGetFirst(JsonElement obj, params string[] keys)
            {
                foreach (var k in keys)
                {
                    if (obj.TryGetProperty(k, out var v))
                    {
                        var extracted = ExtractScalarString(v);
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            return extracted;
                        }
                    }

                    // Paschal-case fallbacks.
                    var alt = k.Length > 0 ? char.ToUpperInvariant(k[0]) + k[1..] : k;
                    if (obj.TryGetProperty(alt, out v))
                    {
                        var extracted = ExtractScalarString(v);
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            return extracted;
                        }
                    }
                }

                return null;
            }

            // Common wrapper keys seen in EFT/SPT data.
            //
            // Important fixed-schema cases:
            // - target: { Item: "locked_office" } (zone-ish keys)
            // - target: { List: ["bigmap"] } (map alias lists)
            //
            // ExtractScalarString already handles arrays, so trying "List" here will return the first
            // non-empty element.
            return TryGetFirst(value,
                "id", "_id",
                "item", "Item",
                "list", "List",
                "value", "key", "name",
                "locationId", "zoneId", "target");
        }

        return null;
    }


    private static int? ExtractRequiredCount(JsonElement node, string nodeType)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!nodeType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Kills", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Skill", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("Level", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var required = TryGetInt(node, "value")
                       ?? TryGetInt(node, "count")
                       ?? TryGetInt(node, "amount")
                       ?? TryGetInt(node, "loyaltyLevel")
                       ?? TryGetInt(node, "level");

        return required is > 0 ? required : null;
    }

    private static IReadOnlyList<QuestItemRequirementDto>? ExtractItemRequirements(JsonElement node, string nodeType)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Focus on item hand-in style requirements in AvailableForFinish.
        // These are the most common “required item” objectives that the UI needs to aggregate.
        //
        // We intentionally treat multi-target lists as a single "choose one" requirement.
        if (!nodeType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            && !nodeType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var targetTpls = ExtractTargetItemTpls(node);
        if (targetTpls.Count == 0)
        {
            return null;
        }

        var qty = TryGetInt(node, "value")
                  ?? TryGetInt(node, "count")
                  ?? TryGetInt(node, "amount")
                  ?? 0;

        if (qty <= 0)
        {
            return null;
        }

        var fir = TryGetBool(node, "onlyFoundInRaid")
                  ?? TryGetBool(node, "onlyfoundinraid")
                  ?? false;

        var match = targetTpls.Count == 1 ? "Exact" : "AnyOf";

        return new[]
        {
            new QuestItemRequirementDto(
                TargetItemTpls: targetTpls,
                TargetItemLabels: null,
                Quantity: qty,
                FoundInRaid: fir,
                TargetMatch: match)
        };
    }

    private static bool TryGet(JsonElement obj, string key, out JsonElement v)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(key, out v))
            {
                return true;
            }

            // Paschal-case fallbacks for mixed-schema inputs.
            var alt = key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
            if (!string.Equals(alt, key, StringComparison.Ordinal) && obj.TryGetProperty(alt, out v))
            {
                return true;
            }
        }

        v = default;
        return false;
    }

    private static IReadOnlyList<string> ExtractTargetItemTpls(JsonElement node)
    {
        if (!node.TryGetProperty("target", out var target))
        {
            // Some schemas use "item" or "items".
            if (TryGet(node, "item", out var item))
                return ExtractStringList(item);
            if (TryGet(node, "items", out var items))
                return ExtractStringList(items);
            return Array.Empty<string>();
        }

        return ExtractStringList(target);
    }

    private static IReadOnlyList<string> ExtractStringList(JsonElement value)
    {
        var list = new List<string>();

        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            if (!string.IsNullOrWhiteSpace(s))
                list.Add(s.Trim());
            return list;
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in value.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.String)
                    continue;
                var s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
            }
            return list;
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            // Common EFT/SPT wrapper for lists: { "IsList": true, "List": ["tpl", ...] }
            if (TryGet(value, "List", out var listVal) && listVal.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in listVal.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.String)
                        continue;
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s.Trim());
                }
                return list;
            }

            // Some wrappers use single keys.
            if (TryGet(value, "id", out var id))
            {
                var s = ExtractScalarString(id);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }

            if (TryGet(value, "item", out var item))
            {
                var s = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }

            if (TryGet(value, "value", out var v))
            {
                var s = ExtractScalarString(v);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s.Trim());
                return list;
            }
        }

        return list;
    }

    private static int? TryGetInt(JsonElement node, string name)
    {
        if (!TryGet(node, name, out var v))
            return null;

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
            return i;

        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out i))
            return i;

        return null;
    }

    private static bool? TryGetBool(JsonElement node, string name)
    {
        if (!TryGet(node, name, out var v))
            return null;

        if (v.ValueKind == JsonValueKind.True)
            return true;
        if (v.ValueKind == JsonValueKind.False)
            return false;

        if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b))
            return b;

        return null;
    }

    private static void TrackUnknown(string conditionType, IDictionary<string, int> unknownConditionTypesOut)
    {
        if (QuestConditionTypes.Known.Contains(conditionType))
        {
            return;
        }

        // Unknowns are tracked as diagnostics, but must not fail the request.
        if (unknownConditionTypesOut.TryGetValue(conditionType, out var current))
        {
            unknownConditionTypesOut[conditionType] = current + 1;
            return;
        }

        unknownConditionTypesOut[conditionType] = 1;
    }
}
