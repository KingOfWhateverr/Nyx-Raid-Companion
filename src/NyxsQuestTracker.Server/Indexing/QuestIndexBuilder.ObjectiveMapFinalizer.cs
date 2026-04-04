using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Maps;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestObjectiveMapFinalizer
{
    private readonly QuestIndexBuilder _owner;

    public QuestObjectiveMapFinalizer(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public IReadOnlyList<QuestIndexObjectiveDto> Finalize(
            string questId,
            string? dbLocation,
            IReadOnlyList<QuestIndexObjectiveDto> objectives,
            MapCatalog? catalog,
            MapResolutionCounters counters)
    {
        if (objectives.Count == 0)
        {
            return objectives;
        }

        var finalized = new List<QuestIndexObjectiveDto>(objectives.Count);



        // Preserve the DB array order for objective roots (AvailableForFinish order).
        // We do this in two phases so ExitStatus can infer map scope from prerequisite gating.
        var provisionalObjectives = new List<(QuestIndexObjectiveDto Objective, List<QuestIndexObjectiveLeafDto> Leaves)>(objectives.Count);

        QuestIndexObjectiveLeafDto ApplyQuestItemHints(QuestIndexObjectiveLeafDto l)
        {
            if (l.RequiredItems is null || l.RequiredItems.Count == 0)
            {
                return l;
            }

            // Mark item requirements that exclusively target quest items.
            // This drives:
            //  - zone-catalog harvesting (type=item, questItem=true),
            //  - leaving Find/Handover map resolution unresolved until manually curated, and
            //  - excluding quest items from the Progress → Items tab.
            var updatedReqs = new List<QuestItemRequirementDto>(l.RequiredItems.Count);
            var anyQuestItemReq = false;
            string? singleQuestItemTpl = null;

            foreach (var req in l.RequiredItems)
            {
                if (req is null || req.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
                {
                    continue;
                }

                var allQuestItems = true;
                for (var i = 0; i < req.TargetItemTpls.Count; i++)
                {
                    var tpl = req.TargetItemTpls[i];
                    if (!_owner._displayNameResolver.IsQuestItemTpl(tpl))
                    {
                        allQuestItems = false;
                        break;
                    }
                }

                var updatedReq = req with { IsQuestItem = allQuestItems ? true : null };
                updatedReqs.Add(updatedReq);

                if (allQuestItems)
                {
                    anyQuestItemReq = true;

                    // Only provide a resolution token when the requirement is unambiguous.
                    if (req.TargetItemTpls.Count == 1)
                    {
                        singleQuestItemTpl ??= req.TargetItemTpls[0];
                    }
                    else
                    {
                        // Multiple quest-item candidates: do not choose a token automatically.
                        singleQuestItemTpl = null;
                    }
                }
            }

            var updatedLeaf = l with { RequiredItems = updatedReqs };

            if (!anyQuestItemReq || string.IsNullOrWhiteSpace(singleQuestItemTpl))
            {
                return updatedLeaf;
            }

            // Only use the item tpl as a "zone token" for item-acquisition leaves.
            // Do NOT attach quest-item tpl tokens to hand-in leaves; they would inherit the find location
            // and incorrectly show a concrete map for turn-in objectives.
            var t = (updatedLeaf.ConditionType ?? string.Empty).Trim();
            if (t.Equals("FindItem", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("CollectItem", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(updatedLeaf.ZoneId))
                {
                    updatedLeaf = updatedLeaf with { ZoneId = singleQuestItemTpl };
                }
            }

            return updatedLeaf;
        }


        // Phase 1: resolve each leaf independently.
        foreach (var objective in objectives)
        {
            var provisional = new List<QuestIndexObjectiveLeafDto>(objective.Leaves.Count);

            foreach (var leaf in objective.Leaves)
            {
                // Propagate quest-level location scope into leaves that do not already carry a location hint.
                // Some quests use MongoId-style location values; MapIdentityRegistry will canonicalize later.
                var leafForResolution = ApplyQuestItemHints(leaf);

                if (string.IsNullOrWhiteSpace(leafForResolution.LocationId) &&
                    !string.IsNullOrWhiteSpace(dbLocation) &&
                    !dbLocation.Equals("any", StringComparison.OrdinalIgnoreCase))
                {
                    leafForResolution = leafForResolution with { LocationId = dbLocation };
                }

                var map = _owner._objectiveMapAssigner.ResolveMap(questId, leafForResolution);
                var objectiveId = $"{questId}:{leafForResolution.ConditionId}";

                map = _owner.NormalizeMapRef(map);
                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : (map.Source != MapSource.Unresolved && map.Source != MapSource.CatalogUnavailable
                        ? ObjectiveResolutionState.Resolved
                        : ObjectiveResolutionState.Unresolved);

                provisional.Add(leafForResolution with
                {
                    ObjectiveId = objectiveId,
                    Map = map,
                    Resolution = resolution,
                });
            }

            provisionalObjectives.Add((objective, provisional));
        }

        // Build a prerequisite lookup for this quest: conditionId -> resolved map.
        // This lets ExitStatus inherit location scope from its CompleteCondition gating.
        var mapByConditionId = new Dictionary<string, MapRefDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var (objective, leaves) in provisionalObjectives)
        {
            foreach (var leaf in leaves)
            {
                if (string.IsNullOrWhiteSpace(leaf.ConditionId) || leaf.Map is null)
                {
                    continue;
                }

                // First-come wins deterministically (flattener traversal + root ordering).
                if (!mapByConditionId.ContainsKey(leaf.ConditionId))
                {
                    mapByConditionId[leaf.ConditionId] = leaf.Map;
                }
            }
        }

        // Phase 1.5: parent-scope inference for tokenless child leaves.
        // Some quest structures (notably VisitPlace) omit any zone/location hint and rely on being grouped under
        // a parent condition that DOES carry a zone/location. When the leaf has a parentId and the parent resolved
        // deterministically (single or multiple maps), inherit that scope.
        for (var i = 0; i < provisionalObjectives.Count; i++)
        {
            var (objective, leaves) = provisionalObjectives[i];
            var updated = new List<QuestIndexObjectiveLeafDto>(leaves.Count);
            var changed = false;

            foreach (var leaf in leaves)
            {
                if (leaf.Map is null ||
                    (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable) ||
                    string.IsNullOrWhiteSpace(leaf.ParentId))
                {
                    updated.Add(leaf);
                    continue;
                }

                if (!mapByConditionId.TryGetValue(leaf.ParentId, out var parentMap))
                {
                    updated.Add(leaf);
                    continue;
                }

                if (parentMap.Source == MapSource.Unresolved || parentMap.Source == MapSource.CatalogUnavailable)
                {
                    updated.Add(leaf);
                    continue;
                }

                // Preserve multiple-map payloads, but mark the source as inference.
                var inferred = parentMap.Source == MapSource.MultipleMaps
                    ? parentMap with { Source = MapSource.SiblingInference }
                    : _owner.NormalizeMapRef(new MapRefDto(parentMap.Id, null, MapSource.SiblingInference));

                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : ObjectiveResolutionState.Resolved;

                updated.Add(leaf with { Map = inferred, Resolution = resolution });
                changed = true;
            }

            if (changed)
            {
                provisionalObjectives[i] = (objective, updated);
            }
        }

        // Build a quest-level eligible map set from any explicit multi-map hints.
        // The quest DB frequently expresses "eligible maps" as a Location.target list under one CounterCreator
        // objective (often paired with HealthEffect), while other objectives in the same quest omit a location hint.
        // ConditionFlattener collapses list-valued targets into comma-delimited strings and stores them in LocationId
        // for CounterCreator leaves; therefore, we must harvest eligible maps from both:
        //  1) explicit Location leaves (when present), and
        //  2) any comma-delimited LocationId hints that expand to multiple concrete maps.
        var eligibleMapIds = new List<string>();
        var eligibleMapIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void AddEligibleMapsFromCommaList(string commaList, List<string> sink, HashSet<string> sinkSet)
        {
            if (string.IsNullOrWhiteSpace(commaList))
            {
                return;
            }

            var canonicalIds = new List<string>();
            var canonicalIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in commaList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
                if (string.IsNullOrWhiteSpace(c))
                {
                    continue;
                }

                if (canonicalIdSet.Add(c))
                {
                    canonicalIds.Add(c);
                }
            }

            if (canonicalIds.Count < 3)
            {
                return;
            }

            foreach (var id in canonicalIds)
            {
                if (sinkSet.Add(id))
                {
                    sink.Add(id);
                }
            }
        }

        foreach (var (_, leaves) in provisionalObjectives)
        {
            foreach (var leaf in leaves)
            {
                if (leaf.Map is not null &&
                    string.Equals(leaf.ConditionType, "Location", StringComparison.OrdinalIgnoreCase) &&
                    leaf.Map.Source == MapSource.MultipleMaps &&
                    leaf.Map.Ids is not null &&
                    leaf.Map.Ids.Count >= 3)
                {
                    foreach (var id in leaf.Map.Ids)
                    {
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        if (eligibleMapIdSet.Add(id))
                        {
                            eligibleMapIds.Add(id);
                        }
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(leaf.LocationId) && leaf.LocationId.Contains(','))
                {
                    AddEligibleMapsFromCommaList(leaf.LocationId, eligibleMapIds, eligibleMapIdSet);
                }
            }
        }

        MapRefDto? eligibleMapRef = null;
        if (eligibleMapIds.Count >= 3)
        {
            var names = eligibleMapIds
                .Select(id => _owner._mapLocale.GetDisplayName(id) ?? id)
                .ToList();

            eligibleMapRef = new MapRefDto(
                Id: null,
                Name: null,
                Source: MapSource.MultipleMaps,
                Ids: eligibleMapIds,
                Names: names);
        }

        // Pre-compute a simple per-objective "scope" for sequence inference.
        // If an objective has exactly one concrete map id across its leaves (excluding unresolved and synthetic ids), use it.
        // Otherwise, it does not contribute a deterministic scope.
        var objectiveScopeIds = new List<string?>(provisionalObjectives.Count);
        foreach (var (_, leaves) in provisionalObjectives)
        {
            var ids = leaves
                .Select(l => l.Map?.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Where(id => !string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
                .Where(id => !string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            objectiveScopeIds.Add(ids.Count == 1 ? ids[0] : null);
        }

        // Phase 2: ExitStatus needs special location inference.
        // 1) If paired with ExitName, resolve the ExitName via quest-zones exit entries.
        // 2) Otherwise, infer from the (unique) resolved map of other sibling leaves in the same objective.
        // 3) Otherwise, if ExitStatus is gated by CompleteCondition(target), infer from the (unique) resolved map
        //    of its prerequisite targets.

        for (var objectiveIndex = 0; objectiveIndex < provisionalObjectives.Count; objectiveIndex++)
        {
            var (objective, provisional) = provisionalObjectives[objectiveIndex];

            var exitNameCandidates = provisional
                .Where(l => string.Equals(l.ConditionType, "ExitName", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.ExitName)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var siblingResolvedMapIds = provisional
                .Where(l => !string.Equals(l.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase))
                .Select(l => l.Map?.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updatedLeaves = new List<QuestIndexObjectiveLeafDto>(provisional.Count);

            foreach (var leaf in provisional)
            {
                if (!string.Equals(leaf.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase) || leaf.Map is null)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                if (leaf.Map.Source != MapSource.Unresolved && leaf.Map.Source != MapSource.CatalogUnavailable)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                // Prefer explicit exitName on the leaf, otherwise use the paired ExitName if unambiguous.
                var exitName = !string.IsNullOrWhiteSpace(leaf.ExitName)
                    ? leaf.ExitName
                    : (exitNameCandidates.Count == 1 ? exitNameCandidates[0] : null);

                MapRefDto? inferred = null;


                if (!string.IsNullOrWhiteSpace(exitName))
                {
                    var exfilMap = _owner._objectiveMapAssigner.ResolveMap(
                        questId,
                        leaf with { ConditionType = "ExitName", Target = exitName, ExitName = exitName });

                    if (exfilMap.Source != MapSource.Unresolved && exfilMap.Source != MapSource.CatalogUnavailable)
                    {
                        inferred = _owner.NormalizeMapRef(exfilMap);
                    }
                }

                if (inferred is null && siblingResolvedMapIds.Count == 1)
                {
                    inferred = _owner.NormalizeMapRef(new MapRefDto(siblingResolvedMapIds[0], null, MapSource.SiblingInference));
                }
                else
                {
                    // Prerequisite inference: if gated by CompleteCondition(target), inherit the unique prerequisite map.
                    var gatedBy = leaf.VisibilityConditionTargets ?? Array.Empty<string>();
                    if (gatedBy.Count > 0)
                    {
                        MapRefDto? candidate = null;

                        foreach (var targetId in gatedBy)
                        {
                            if (string.IsNullOrWhiteSpace(targetId))
                            {
                                continue;
                            }

                            if (!mapByConditionId.TryGetValue(targetId, out var targetMap))
                            {
                                continue;
                            }

                            if (targetMap.Source == MapSource.Unresolved || targetMap.Source == MapSource.CatalogUnavailable)
                            {
                                continue;
                            }

                            if (candidate is null)
                            {
                                candidate = targetMap;
                                continue;
                            }

                            // Require the prerequisite maps to collapse to a single deterministic candidate.
                            var sameSingle = !string.IsNullOrWhiteSpace(candidate.Id) &&
                                             !string.IsNullOrWhiteSpace(targetMap.Id) &&
                                             string.Equals(candidate.Id, targetMap.Id, StringComparison.OrdinalIgnoreCase);

                            var sameMultiple = candidate.Source == MapSource.MultipleMaps &&
                                               targetMap.Source == MapSource.MultipleMaps &&
                                               candidate.Ids is not null && targetMap.Ids is not null &&
                                               candidate.Ids.SequenceEqual(targetMap.Ids, StringComparer.OrdinalIgnoreCase);

                            if (sameSingle || sameMultiple)
                            {
                                continue;
                            }

                            candidate = null;
                            break;
                        }

                        if (candidate is not null)
                        {
                            inferred = candidate.Source == MapSource.MultipleMaps
                                ? candidate with { Source = MapSource.SiblingInference }
                                : _owner.NormalizeMapRef(new MapRefDto(candidate.Id, null, MapSource.SiblingInference));
                        }
                    }

                    // Sequence inference: if an ExitStatus objective is surrounded by location-scoped objectives,
                    // inherit the nearest (prefer forward) concrete map scope.
                    if (inferred is null)
                    {
                        for (var d = 1; d < objectiveScopeIds.Count; d++)
                        {
                            var forward = objectiveIndex + d;
                            if (forward < objectiveScopeIds.Count && objectiveScopeIds[forward] is not null)
                            {
                                inferred = _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[forward], null, MapSource.SiblingInference));
                                break;
                            }

                            var back = objectiveIndex - d;
                            if (back >= 0 && objectiveScopeIds[back] is not null)
                            {
                                inferred = _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[back], null, MapSource.SiblingInference));
                                break;
                            }
                        }
                    }

                    // Eligible map allow-list inference: apply a quest-level location allow-list when present.
                    if (inferred is null && eligibleMapRef is not null)
                    {
                        inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                    }
                }

                // Sequence inference: if no other deterministic hints exist, infer from the nearest objective
                // in this quest that resolved to exactly one concrete map.
                // Prefer the closest objective by index distance, scanning outward.
                if (inferred is null)
                {
                    for (var distance = 1; distance < provisionalObjectives.Count; distance++)
                    {
                        var prior = objectiveIndex - distance;
                        var next = objectiveIndex + distance;

                        string? scope = null;
                        if (next < objectiveScopeIds.Count)
                        {
                            scope = objectiveScopeIds[next];
                        }

                        if (scope is null && prior >= 0)
                        {
                            scope = objectiveScopeIds[prior];
                        }

                        if (!string.IsNullOrWhiteSpace(scope))
                        {
                            inferred = _owner.NormalizeMapRef(new MapRefDto(scope, null, MapSource.SiblingInference));
                            break;
                        }
                    }
                }

                // Eligible-map inference: if the quest provides an explicit multi-map allow-list and the
                // ExitStatus objective has no map hint, scope it to that allow-list.
                if (inferred is null && eligibleMapRef is not null)
                {
                    inferred = eligibleMapRef with { Source = MapSource.RuleBased };
                }

                // Final fallback: some quests intentionally allow extracting from *any* map (no ExitName/Location/InZone
                // hints, no prerequisite gating, and no other deterministic map-scoped objectives).
                // In those cases, leaving ExitStatus as Unresolved is misleading; treat it as the synthetic
                // Any Location map.
                //
                // IMPORTANT: Only apply this when the quest itself provides no deterministic concrete map scope.
                // If the quest has other map-scoped objectives, keep ExitStatus unresolved so the UI continues
                // to surface missing inference/mapping rather than silently broadening the scope.
                if (inferred is null)
                {
                    var questHasAnyDeterministicMapScope = objectiveScopeIds.Any(id => !string.IsNullOrWhiteSpace(id));
                    if (!questHasAnyDeterministicMapScope)
                    {
                        inferred = ObjectiveMapTables.AnyLocation() with { Source = MapSource.RuleBased };
                    }
                }

                if (inferred is null)
                {
                    counters.Observe(leaf);
                    updatedLeaves.Add(leaf);
                    continue;
                }

                var isKnown = NyxsQuestTracker.Core.Indexing.QuestConditionTypes.IsKnown(leaf.ConditionType);
                var resolution = !isKnown
                    ? ObjectiveResolutionState.Unknown
                    : ObjectiveResolutionState.Resolved;

                var updated = leaf with
                {
                    Map = inferred,
                    Resolution = resolution,
                };

                counters.Observe(updated);
                updatedLeaves.Add(updated);
            }

            // After maps + locale texts are finalized, observe quest zone tokens (no inference).
            foreach (var leaf in updatedLeaves)
            {
                _owner.ObserveQuestZones(questId: questId, leaf: leaf);
            }

            // Preserve flattener traversal order for leaves (fixed schema container traversal).
            finalized.Add(objective with { Leaves = updatedLeaves });
        }

        return finalized;
    }
}
