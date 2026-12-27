using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    private static void Walk(
        JsonElement node,
        string rootId,
        string path,
        int depth,
        LocationHints inheritedHints,
        List<TaskIndexObjectiveLeafDto> leaves,
        IDictionary<string, int> unknownConditionTypesOut)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new TaskDataBoundsException(
                message: "Task condition node is not a JSON object.",
                conditionType: null,
                path: path,
                rawJsonExcerpt: node.GetRawText());
        }

        var nodeType = TryGetString(node, "conditionType");
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            throw new TaskDataBoundsException(
                message: "Task condition node is missing required 'conditionType'.",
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
            leaves.Add(new TaskIndexObjectiveLeafDto(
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
                VisibilityConditionTargets: visibilityConditionTargets,
                WeaponAssembly: ExtractWeaponAssemblyRequirement(node, nodeType),
                RaidConstraints: ExtractStandaloneRaidConstraints(node, nodeType),
                LiveCondition: ReadLiveCondition(node, nodeType)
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

            // CounterCreator children often carry the location hints that an ExitStatus leaf needs.
            // Keep those hints on the CounterCreator leaf so later map resolution still has them.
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
            var primaryChildPriority = -1;
            for (var c = 0; c < children.Count; c++)
            {
                var ct = TryGetString(children[c], "conditionType");
                if (ct is null || ct.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // CounterCreator bundles often combine a spatial gameplay objective with modifier/filter
                // siblings (e.g. Equipment + ExitStatus + Location). Prioritize Kills, then other spatial
                // gameplay actions, ahead of modifier/filter children so map resolution does not misroute
                // the objective into a synthetic category like equipment_progress.
                var priority = GetCounterCreatorChildPriority(ct);
                if (primaryChildIndex < 0 || priority > primaryChildPriority)
                {
                    primaryChildIndex = c;
                    primaryChildType = ct;
                    primaryChildPriority = priority;
                    childHintFill = LocationHints.FromTuple(ExtractLocationHints(children[c]));
                    if (priority == CounterCreatorKillsPriority)
                    {
                        break;
                    }
                }
            }

            var counterThreshold = TryGetInt(node, "value")
                                   ?? TryGetInt(node, "count")
                                   ?? TryGetInt(node, "amount");
            var requiredCount = counterThreshold is > 0
                ? counterThreshold
                : ExtractRequiredCount(node, primaryChildType ?? nodeType);
            var requiredItems = children
                .SelectMany(child => ExtractItemRequirements(child, TryGetString(child, "conditionType") ?? string.Empty) ?? [])
                .ToArray();
            var effectiveHintsForLeaf = effectiveHints
                .MergeFillOnly(siblingLocationFill)
                .MergeFillOnly(siblingChildHintFill)
                .MergeFillOnly(childHintFill);

            // Best-effort synthetic label for CounterCreator roots (often used for raid-outcome fail rules).
            var syntheticText = TryBuildSyntheticObjectiveText(nodeType, node, effectiveHintsForLeaf);

            leaves.Add(new TaskIndexObjectiveLeafDto(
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
                RequiredItems: requiredItems.Length == 0 ? null : requiredItems,
                Map: new MapRefDto(Id: null, Name: null, Source: MapSource.Unresolved),
                ConditionIndex: conditionIndex,
                ParentId: parentId,
                VisibilityConditionTargets: visibilityConditionTargets,
                WeaponAssembly: ExtractWeaponAssemblyRequirement(node, nodeType),
                RaidConstraints: ExtractCounterCreatorRaidConstraints([node, .. children])
            ));

            return;
        }

        var effectiveHintsForChildren = effectiveHints;

        for (var i = 0; i < children.Count; i++)
        {
            Walk(children[i], rootId, path: $"{path}/{i}", depth: depth + 1, inheritedHints: effectiveHintsForChildren, leaves, unknownConditionTypesOut);
        }
    }

    private const int CounterCreatorKillsPriority = 3;

    private static int GetCounterCreatorChildPriority(string conditionType)
    {
        if (conditionType.Equals("Kills", StringComparison.OrdinalIgnoreCase))
        {
            return CounterCreatorKillsPriority;
        }

        if (conditionType.Equals("Shots", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("ExitName", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("VisitPlace", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("InZone", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("ConditionInZone", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("PlaceBeacon", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("LeaveItemAtLocation", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("LeaveItemAtLocationCondition", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("PlaceItem", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("Plant", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("LaunchFlare", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("UseItem", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("LocationTrigger", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("SearchAndDestroy", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (conditionType.Equals("Equipment", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("HealthBuff", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("HealthEffect", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("HealthEffects", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("Location", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("Time", StringComparison.OrdinalIgnoreCase)
            || conditionType.Equals("BodyPart", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        return 1;
    }
}
