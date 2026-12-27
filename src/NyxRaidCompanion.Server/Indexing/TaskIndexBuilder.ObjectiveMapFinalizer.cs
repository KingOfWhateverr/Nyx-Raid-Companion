using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Maps;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskObjectiveMapFinalizer
{
    private readonly TaskIndexBuilder _owner;

    public TaskObjectiveMapFinalizer(TaskIndexBuilder owner)
    {
        _owner = owner;
    }

    public IReadOnlyList<TaskIndexObjectiveDto> Finalize(
        string taskId,
        string? dbLocation,
        IReadOnlyList<TaskIndexObjectiveDto> objectives,
        MapResolutionCounters counters)
    {
        if (objectives.Count == 0)
        {
            return objectives;
        }

        // Preserve DB objective order across passes.
        var provisionalObjectives = BuildInitialProvisionalObjectives(taskId, dbLocation, objectives);

        // Resolve parents first so their maps inform the allowlist for ExitStatus and sibling inference.
        RunParentIdPass(provisionalObjectives);
        var eligibleMapRef = CollectEligibleMapAllowList(provisionalObjectives);
        RunExitStatusAndSiblingPass(taskId, provisionalObjectives, eligibleMapRef);

        // An unambiguous English text hint can unlock ExitStatus or sibling matches on a second pass.
        if (RunLocaleHintPass(provisionalObjectives))
        {
            RunExitStatusAndSiblingPass(taskId, provisionalObjectives, eligibleMapRef);
        }

        // Apply AnyLocation last so unresolved spatial and task-item tokens remain visible.
        RunAnyLocationFallbackAndObserve(provisionalObjectives, counters, _owner.NormalizeMapRef);

        var finalized = new List<TaskIndexObjectiveDto>(provisionalObjectives.Count);
        foreach (var (objective, leaves) in provisionalObjectives)
        {
            finalized.Add(objective with { Leaves = leaves });
        }

        return finalized;
    }

    private List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> BuildInitialProvisionalObjectives(
        string taskId,
        string? dbLocation,
        IReadOnlyList<TaskIndexObjectiveDto> objectives)
    {
        var provisionalObjectives = new List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)>(objectives.Count);

        foreach (var objective in objectives)
        {
            var provisional = new List<TaskIndexObjectiveLeafDto>(objective.Leaves.Count);

            foreach (var leaf in objective.Leaves)
            {
                var leafForResolution = ApplyTaskItemHints(leaf);
                var map = _owner._objectiveMapAssigner.ResolveMap(taskId, leafForResolution, dbLocation);
                map = _owner.NormalizeMapRef(map);

                provisional.Add(leafForResolution with
                {
                    ObjectiveId = $"{taskId}:{leafForResolution.ConditionId}",
                    Map = map,
                    Resolution = DetermineResolutionState(leaf.ConditionType, map)
                });
            }

            provisionalObjectives.Add((objective, provisional));
        }

        return provisionalObjectives;
    }

    private TaskIndexObjectiveLeafDto ApplyTaskItemHints(TaskIndexObjectiveLeafDto l)
    {
        if (l.RequiredItems is null || l.RequiredItems.Count == 0)
        {
            return l;
        }

        var updatedReqs = new List<TaskItemRequirementDto>(l.RequiredItems.Count);
        var anyTaskItemReq = false;
        string? singleTaskItemTpl = null;

        foreach (var req in l.RequiredItems)
        {
            if (req is null || req.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
            {
                continue;
            }

            var allTaskItems = true;
            for (var i = 0; i < req.TargetItemTpls.Count; i++)
            {
                if (!_owner._displayNameResolver.IsTaskItemTpl(req.TargetItemTpls[i]))
                {
                    allTaskItems = false;
                    break;
                }
            }

            updatedReqs.Add(req with { IsTaskItem = allTaskItems ? true : null });

            if (allTaskItems)
            {
                anyTaskItemReq = true;
                singleTaskItemTpl = req.TargetItemTpls.Count == 1
                    ? (singleTaskItemTpl ?? req.TargetItemTpls[0])
                    : null;
            }
        }

        var updatedLeaf = l with { RequiredItems = updatedReqs };
        if (!anyTaskItemReq || string.IsNullOrWhiteSpace(singleTaskItemTpl))
        {
            return updatedLeaf;
        }

        // Only attach task-item tpl token to acquisition leaves; hand-ins map to HandIn.
        var t = (updatedLeaf.ConditionType ?? string.Empty).Trim();
        if ((t.Equals("FindItem", StringComparison.OrdinalIgnoreCase) ||
             t.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)) &&
            string.IsNullOrWhiteSpace(updatedLeaf.ZoneId))
        {
            updatedLeaf = updatedLeaf with { ZoneId = singleTaskItemTpl };
        }

        return updatedLeaf;
    }

    private void RunParentIdPass(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives)
    {
        var mapByConditionId = BuildMapByConditionId(provisionalObjectives);

        for (var i = 0; i < provisionalObjectives.Count; i++)
        {
            var (objective, leaves) = provisionalObjectives[i];
            var updated = new List<TaskIndexObjectiveLeafDto>(leaves.Count);
            var changed = false;

            foreach (var leaf in leaves)
            {
                if (!IsUnresolved(leaf.Map) ||
                    string.IsNullOrWhiteSpace(leaf.ParentId) ||
                    !mapByConditionId.TryGetValue(leaf.ParentId, out var parentMap) ||
                    IsUnresolved(parentMap))
                {
                    updated.Add(leaf);
                    continue;
                }

                var inferred = parentMap.Source == MapSource.MultipleMaps
                    ? parentMap with { Source = MapSource.SiblingInference }
                    : _owner.NormalizeMapRef(new MapRefDto(parentMap.Id, null, MapSource.SiblingInference));

                updated.Add(leaf with
                {
                    Map = inferred,
                    Resolution = DetermineResolutionState(leaf.ConditionType, inferred)
                });
                changed = true;
            }

            if (changed)
            {
                provisionalObjectives[i] = (objective, updated);
            }
        }
    }

    private MapRefDto? CollectEligibleMapAllowList(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives)
    {
        var eligibleMapIds = new List<string>();
        var eligibleMapIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                        if (!string.IsNullOrWhiteSpace(id) && eligibleMapIdSet.Add(id))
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

        if (eligibleMapIds.Count < 3)
        {
            return null;
        }

        var names = eligibleMapIds
            .Select(id => _owner._mapLocale.GetDisplayName(id) ?? id)
            .ToList();

        return new MapRefDto(
            Id: null,
            Name: null,
            Source: MapSource.MultipleMaps,
            Ids: eligibleMapIds,
            Names: names);
    }

    private static void AddEligibleMapsFromCommaList(string commaList, List<string> sink, HashSet<string> sinkSet)
    {
        var resolvedMapIds = new List<string>();
        var resolvedMapIdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in commaList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(raw))
            {
                continue;
            }

            var c = MapIdentityRegistry.TryResolveCanonicalId(raw);
            if (!string.IsNullOrWhiteSpace(c) && resolvedMapIdSet.Add(c))
            {
                resolvedMapIds.Add(c);
            }
        }

        if (resolvedMapIds.Count < 3)
        {
            return;
        }

        foreach (var id in resolvedMapIds)
        {
            if (sinkSet.Add(id))
            {
                sink.Add(id);
            }
        }
    }

    private void RunExitStatusAndSiblingPass(
        string taskId,
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives,
        MapRefDto? eligibleMapRef)
    {
        var mapByConditionId = BuildMapByConditionId(provisionalObjectives);
        var objectiveScopeIds = ComputeObjectiveScopeIds(provisionalObjectives);

        var concreteTaskMaps = objectiveScopeIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var uniqueTaskConcreteMapId = concreteTaskMaps.Count == 1 ? concreteTaskMaps[0] : null;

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
                .Where(IsConcreteMapId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var updatedLeaves = new List<TaskIndexObjectiveLeafDto>(provisional.Count);
            var changed = false;

            foreach (var leaf in provisional)
            {
                if (!IsUnresolved(leaf.Map))
                {
                    updatedLeaves.Add(leaf);
                    continue;
                }

                MapRefDto? inferred = null;

                if (string.Equals(leaf.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase))
                {
                    inferred = InferExitStatusMap(
                        taskId,
                        leaf,
                        objectiveIndex,
                        exitNameCandidates,
                        siblingResolvedMapIds,
                        mapByConditionId,
                        objectiveScopeIds,
                        eligibleMapRef);
                }
                else if (string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase) &&
                         string.IsNullOrWhiteSpace(leaf.ZoneId) &&
                         string.IsNullOrWhiteSpace(leaf.LocationId) &&
                         !string.IsNullOrWhiteSpace(uniqueTaskConcreteMapId))
                {
                    var englishText = ResolveEnglishObjectiveText(leaf);
                    if (string.IsNullOrWhiteSpace(englishText) ||
                        !englishText.Contains("any location", StringComparison.OrdinalIgnoreCase))
                    {
                        inferred = _owner.NormalizeMapRef(
                            new MapRefDto(uniqueTaskConcreteMapId, null, MapSource.SiblingInference));
                    }
                }

                if (inferred is null || IsUnresolved(inferred))
                {
                    updatedLeaves.Add(leaf);
                    continue;
                }

                updatedLeaves.Add(leaf with
                {
                    Map = inferred,
                    Resolution = DetermineResolutionState(leaf.ConditionType, inferred)
                });
                changed = true;
            }

            if (changed)
            {
                provisionalObjectives[objectiveIndex] = (objective, updatedLeaves);
            }
        }
    }

    private MapRefDto? InferExitStatusMap(
        string taskId,
        TaskIndexObjectiveLeafDto leaf,
        int objectiveIndex,
        IReadOnlyList<string?> exitNameCandidates,
        IReadOnlyList<string?> siblingResolvedMapIds,
        IReadOnlyDictionary<string, MapRefDto> mapByConditionId,
        IReadOnlyList<string?> objectiveScopeIds,
        MapRefDto? eligibleMapRef)
    {
        var exitName = !string.IsNullOrWhiteSpace(leaf.ExitName)
            ? leaf.ExitName
            : (exitNameCandidates.Count == 1 ? exitNameCandidates[0] : null);

        if (!string.IsNullOrWhiteSpace(exitName))
        {
            var exfilMap = _owner._objectiveMapAssigner.ResolveMap(
                taskId,
                leaf with { ConditionType = "ExitName", Target = exitName, ExitName = exitName });

            if (!IsUnresolved(exfilMap))
            {
                return _owner.NormalizeMapRef(exfilMap);
            }
        }

        if (siblingResolvedMapIds.Count == 1 && !string.IsNullOrWhiteSpace(siblingResolvedMapIds[0]))
        {
            return _owner.NormalizeMapRef(new MapRefDto(siblingResolvedMapIds[0], null, MapSource.SiblingInference));
        }

        var visibilityTargets = leaf.VisibilityConditionTargets ?? Array.Empty<string>();
        if (visibilityTargets.Count > 0)
        {
            var prerequisiteMap = ResolveUniquePrerequisiteMap(visibilityTargets, mapByConditionId);
            if (prerequisiteMap is not null)
            {
                return prerequisiteMap.Source == MapSource.MultipleMaps
                    ? prerequisiteMap with { Source = MapSource.SiblingInference }
                    : _owner.NormalizeMapRef(new MapRefDto(prerequisiteMap.Id, null, MapSource.SiblingInference));
            }
        }

        for (var distance = 1; distance < objectiveScopeIds.Count; distance++)
        {
            var next = objectiveIndex + distance;
            if (next < objectiveScopeIds.Count && !string.IsNullOrWhiteSpace(objectiveScopeIds[next]))
            {
                return _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[next], null, MapSource.SiblingInference));
            }

            var prior = objectiveIndex - distance;
            if (prior >= 0 && !string.IsNullOrWhiteSpace(objectiveScopeIds[prior]))
            {
                return _owner.NormalizeMapRef(new MapRefDto(objectiveScopeIds[prior], null, MapSource.SiblingInference));
            }
        }

        return eligibleMapRef is not null
            ? eligibleMapRef with { Source = MapSource.RuleBased }
            : null;
    }

    private static MapRefDto? ResolveUniquePrerequisiteMap(
        IReadOnlyList<string> visibilityTargets,
        IReadOnlyDictionary<string, MapRefDto> mapByConditionId)
    {
        MapRefDto? candidate = null;

        foreach (var targetId in visibilityTargets)
        {
            if (string.IsNullOrWhiteSpace(targetId) ||
                !mapByConditionId.TryGetValue(targetId, out var targetMap) ||
                IsUnresolved(targetMap))
            {
                continue;
            }

            if (candidate is null)
            {
                candidate = targetMap;
                continue;
            }

            var sameSingle = !string.IsNullOrWhiteSpace(candidate.Id) &&
                             !string.IsNullOrWhiteSpace(targetMap.Id) &&
                             string.Equals(candidate.Id, targetMap.Id, StringComparison.OrdinalIgnoreCase);

            var sameMultiple = candidate.Source == MapSource.MultipleMaps &&
                               targetMap.Source == MapSource.MultipleMaps &&
                               candidate.Ids is not null && targetMap.Ids is not null &&
                               candidate.Ids.SequenceEqual(targetMap.Ids, StringComparer.OrdinalIgnoreCase);

            if (!sameSingle && !sameMultiple)
            {
                return null;
            }
        }

        return candidate;
    }

    private bool RunLocaleHintPass(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives)
    {
        var anyResolved = false;

        for (var i = 0; i < provisionalObjectives.Count; i++)
        {
            var (objective, leaves) = provisionalObjectives[i];
            var updated = new List<TaskIndexObjectiveLeafDto>(leaves.Count);
            var changed = false;

            foreach (var leaf in leaves)
            {
                if (!IsUnresolved(leaf.Map))
                {
                    updated.Add(leaf);
                    continue;
                }

                var type = (leaf.ConditionType ?? string.Empty).Trim();
                // Do not let non-task item FindItem objectives match map names inside generic item titles (e.g. keys).
                if ((type.Equals("FindItem", StringComparison.OrdinalIgnoreCase) ||
                     type.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)) &&
                    !ObjectiveMapAssigner.HasTaskItemOnlyRequirement(leaf) &&
                    string.IsNullOrWhiteSpace(leaf.ZoneId))
                {
                    updated.Add(leaf);
                    continue;
                }

                var englishObjectiveText = ResolveEnglishObjectiveText(leaf);
                var localeHint = _owner._objectiveMapAssigner.TryResolveLocaleHint(englishObjectiveText);
                if (localeHint is null || IsUnresolved(localeHint))
                {
                    updated.Add(leaf);
                    continue;
                }

                var normalized = _owner.NormalizeMapRef(localeHint);
                updated.Add(leaf with
                {
                    Map = normalized,
                    Resolution = DetermineResolutionState(leaf.ConditionType, normalized)
                });
                changed = true;
                anyResolved = true;
            }

            if (changed)
            {
                provisionalObjectives[i] = (objective, updated);
            }
        }

        return anyResolved;
    }

    private string? ResolveEnglishObjectiveText(TaskIndexObjectiveLeafDto leaf)
    {
        if (!string.IsNullOrWhiteSpace(leaf.ObjectiveLocaleKey)
            && _owner._displayNameResolver.TryGetEnglishGlobalLocaleValue(leaf.ObjectiveLocaleKey, out var byLocaleKey)
            && !string.IsNullOrWhiteSpace(byLocaleKey))
        {
            return byLocaleKey;
        }

        if (!string.IsNullOrWhiteSpace(leaf.ConditionId))
        {
            var cid = leaf.ConditionId.Trim();
            foreach (var key in new[] { cid, $"{cid} description", $"{cid} name", $"{cid} title" })
            {
                if (_owner._displayNameResolver.TryGetEnglishGlobalLocaleValue(key, out var byCid)
                    && !string.IsNullOrWhiteSpace(byCid))
                {
                    return byCid;
                }
            }
        }

        return leaf.ObjectiveText;
    }

    private static void RunAnyLocationFallbackAndObserve(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives,
        MapResolutionCounters counters,
        Func<MapRefDto, MapRefDto> normalizeMapRef)
    {
        var taskHasAnyConcreteMapScope = provisionalObjectives
            .SelectMany(pair => pair.Leaves)
            .Any(leaf => IsConcreteMapId(leaf.Map?.Id));

        for (var i = 0; i < provisionalObjectives.Count; i++)
        {
            var (objective, leaves) = provisionalObjectives[i];
            var updated = new List<TaskIndexObjectiveLeafDto>(leaves.Count);
            var changed = false;

            foreach (var leaf in leaves)
            {
                var finalLeaf = leaf;

                if (IsUnresolved(leaf.Map) && !ShouldRemainUnresolved(leaf, taskHasAnyConcreteMapScope))
                {
                    var fallback = normalizeMapRef(ObjectiveMapTables.AnyLocation());
                    finalLeaf = leaf with
                    {
                        Map = fallback,
                        Resolution = DetermineResolutionState(leaf.ConditionType, fallback)
                    };
                    changed = true;
                }

                counters.Observe(finalLeaf);
                updated.Add(finalLeaf);
            }

            if (changed)
            {
                provisionalObjectives[i] = (objective, updated);
            }
        }
    }

    private static bool ShouldRemainUnresolved(TaskIndexObjectiveLeafDto leaf, bool taskHasAnyConcreteMapScope)
    {
        var type = (leaf.ConditionType ?? string.Empty).Trim();

        switch (type)
        {
            case "PlaceBeacon":
            case "LeaveItemAtLocation":
            case "PlaceItem":
            case "LeaveItemAtLocationCondition":
            case "VisitPlace":
            case "InZone":
            case "ConditionInZone":
            case "ExitName":
                return true;

            case "FindItem":
            case "CollectItem":
                return ObjectiveMapAssigner.HasTaskItemOnlyRequirement(leaf) ||
                       !string.IsNullOrWhiteSpace(leaf.ZoneId);

            case "ExitStatus":
                return !string.IsNullOrWhiteSpace(leaf.ExitName) || taskHasAnyConcreteMapScope;

            case "Kills":
                return !string.IsNullOrWhiteSpace(leaf.ZoneId);

            default:
                return false;
        }
    }

    private static Dictionary<string, MapRefDto> BuildMapByConditionId(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives)
    {
        var mapByConditionId = new Dictionary<string, MapRefDto>(StringComparer.OrdinalIgnoreCase);

        foreach (var (_, leaves) in provisionalObjectives)
        {
            foreach (var leaf in leaves)
            {
                if (!string.IsNullOrWhiteSpace(leaf.ConditionId) &&
                    leaf.Map is not null &&
                    !mapByConditionId.ContainsKey(leaf.ConditionId))
                {
                    mapByConditionId[leaf.ConditionId] = leaf.Map;
                }
            }
        }

        return mapByConditionId;
    }

    private static List<string?> ComputeObjectiveScopeIds(
        List<(TaskIndexObjectiveDto Objective, List<TaskIndexObjectiveLeafDto> Leaves)> provisionalObjectives)
    {
        var objectiveScopeIds = new List<string?>(provisionalObjectives.Count);

        foreach (var (_, leaves) in provisionalObjectives)
        {
            var ids = leaves
                .Select(l => l.Map?.Id)
                .Where(IsConcreteMapId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            objectiveScopeIds.Add(ids.Count == 1 ? ids[0] : null);
        }

        return objectiveScopeIds;
    }

    private static bool IsConcreteMapId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        return !string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.TaskId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.SellId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.EquipmentId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(id, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnresolved(MapRefDto? map)
        => map is null || map.Source == MapSource.Unresolved || map.Source == MapSource.CatalogUnavailable;

    private static ObjectiveResolutionState DetermineResolutionState(string? conditionType, MapRefDto map)
    {
        if (!TaskConditionTypes.IsKnown(conditionType))
        {
            return ObjectiveResolutionState.Unknown;
        }

        return IsUnresolved(map)
            ? ObjectiveResolutionState.Unresolved
            : ObjectiveResolutionState.Resolved;
    }
}
