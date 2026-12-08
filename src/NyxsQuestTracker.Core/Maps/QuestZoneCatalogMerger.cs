using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Deterministically merges quest zone catalogs with explicit override precedence.
/// </summary>
public static class QuestZoneCatalogMerger
{
    private const int MinimumCatalogVersion = 6;

    public static QuestZoneCatalogFileDto Merge(
        QuestZoneCatalogFileDto? baselineOrAutoDerived,
        QuestZoneCatalogFileDto? overrides)
    {
        var version = Math.Max(
            MinimumCatalogVersion,
            Math.Max(baselineOrAutoDerived?.Version ?? 0, overrides?.Version ?? 0));

        var maps = new Dictionary<string, Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>>(
            StringComparer.OrdinalIgnoreCase);

        if (baselineOrAutoDerived?.Maps is not null)
        {
            CopyMaps(baselineOrAutoDerived.Maps, maps);
        }

        var overriddenGlobalZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var overriddenScopedOccurrences = new List<(string ZoneId, string QuestId, string ConditionId)>();

        if (overrides?.Maps is not null)
        {
            CollectOverrideTargets(overrides.Maps, overriddenGlobalZones, overriddenScopedOccurrences);
            RemoveOverriddenEntries(maps, overriddenGlobalZones, overriddenScopedOccurrences);
            CopyMaps(overrides.Maps, maps);
        }

        var mappedZoneIds = CollectAllMappedZoneIds(maps);

        var unassigned = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase);
        if (baselineOrAutoDerived?.UnassignedZones is not null)
        {
            CopyUnassigned(baselineOrAutoDerived.UnassignedZones, unassigned);
        }

        if (overrides?.UnassignedZones is not null)
        {
            CopyUnassigned(overrides.UnassignedZones, unassigned);
        }

        foreach (var mappedZoneId in mappedZoneIds)
        {
            unassigned.Remove(mappedZoneId);
        }

        var sortedMaps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapKey in maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var sortedMap = new QuestZoneCatalogFileMapDto();
            var rawBuckets = maps[mapKey];
            foreach (var typeKey in rawBuckets.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var rawZones = rawBuckets[typeKey];
                if (rawZones.Count == 0)
                {
                    continue;
                }

                var sortedZones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
                foreach (var zoneKey in rawZones.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                {
                    sortedZones[zoneKey] = SortZone(rawZones[zoneKey]);
                }

                sortedMap[typeKey] = sortedZones;
            }

            if (sortedMap.Count > 0)
            {
                sortedMaps[mapKey] = sortedMap;
            }
        }

        var sortedUnassigned = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var zoneKey in unassigned.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            sortedUnassigned[zoneKey] = SortUnassignedZone(unassigned[zoneKey]);
        }

        return new QuestZoneCatalogFileDto
        {
            Version = version,
            Maps = sortedMaps,
            UnassignedZones = sortedUnassigned
        };
    }

    public static ISet<string> CollectAllMappedZoneIds(QuestZoneCatalogFileDto? catalog)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog?.Maps is null)
        {
            return result;
        }

        foreach (var mapKv in catalog.Maps)
        {
            if (mapKv.Value is null)
            {
                continue;
            }

            foreach (var typeKv in mapKv.Value)
            {
                if (typeKv.Value is null)
                {
                    continue;
                }

                foreach (var zoneKey in typeKv.Value.Keys)
                {
                    if (!string.IsNullOrWhiteSpace(zoneKey))
                    {
                        result.Add(zoneKey.Trim());
                    }
                }
            }
        }

        return result;
    }

    public static ISet<string> CollectReferencedQuestIds(QuestZoneCatalogFileDto? catalog)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog is null)
        {
            return result;
        }

        if (catalog.Maps is not null)
        {
            foreach (var mapKv in catalog.Maps)
            {
                if (mapKv.Value is null)
                {
                    continue;
                }

                foreach (var typeKv in mapKv.Value)
                {
                    if (typeKv.Value is null)
                    {
                        continue;
                    }

                    foreach (var zoneKv in typeKv.Value)
                    {
                        if (zoneKv.Value?.Quests is null)
                        {
                            continue;
                        }

                        foreach (var questId in zoneKv.Value.Quests.Keys)
                        {
                            if (!string.IsNullOrWhiteSpace(questId))
                            {
                                result.Add(questId.Trim());
                            }
                        }
                    }
                }
            }
        }

        if (catalog.UnassignedZones is not null)
        {
            foreach (var unassigned in catalog.UnassignedZones.Values)
            {
                if (unassigned?.Occurrences is null)
                {
                    continue;
                }

                foreach (var occ in unassigned.Occurrences.Values)
                {
                    if (!string.IsNullOrWhiteSpace(occ?.QuestId))
                    {
                        result.Add(occ.QuestId.Trim());
                    }
                }
            }
        }

        return result;
    }

    private static void CopyMaps(
        IDictionary<string, QuestZoneCatalogFileMapDto> sourceMaps,
        Dictionary<string, Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>> targetMaps)
    {
        foreach (var mapKv in sourceMaps)
        {
            var mapId = Normalize(mapKv.Key);
            if (mapId is null || mapKv.Value is null)
            {
                continue;
            }

            if (!targetMaps.TryGetValue(mapId, out var targetBuckets))
            {
                targetBuckets = new Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>(StringComparer.OrdinalIgnoreCase);
                targetMaps[mapId] = targetBuckets;
            }

            foreach (var typeKv in mapKv.Value)
            {
                var zoneType = Normalize(typeKv.Key);
                if (zoneType is null || typeKv.Value is null)
                {
                    continue;
                }

                if (!targetBuckets.TryGetValue(zoneType, out var targetZones))
                {
                    targetZones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
                    targetBuckets[zoneType] = targetZones;
                }

                foreach (var zoneKv in typeKv.Value)
                {
                    var zoneId = Normalize(zoneKv.Key);
                    if (zoneId is null)
                    {
                        continue;
                    }

                    var srcZone = zoneKv.Value ?? new QuestZoneCatalogFileZoneDto();
                    if (!targetZones.TryGetValue(zoneId, out var dstZone))
                    {
                        dstZone = new QuestZoneCatalogFileZoneDto();
                        targetZones[zoneId] = dstZone;
                    }

                    if (srcZone.QuestItem.HasValue)
                    {
                        dstZone.QuestItem = srcZone.QuestItem;
                    }

                    if (srcZone.Quests is not null && srcZone.Quests.Count > 0)
                    {
                        dstZone.Quests ??= new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(
                            StringComparer.OrdinalIgnoreCase);
                        MergeQuestOccurrences(srcZone.Quests, dstZone.Quests);
                    }
                }
            }
        }
    }

    private static void MergeQuestOccurrences(
        IDictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>> source,
        Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>> target)
    {
        foreach (var questKv in source)
        {
            var questId = Normalize(questKv.Key);
            if (questId is null)
            {
                continue;
            }

            if (!target.TryGetValue(questId, out var targetConditions))
            {
                targetConditions = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(
                    StringComparer.OrdinalIgnoreCase);
                target[questId] = targetConditions;
            }

            if (questKv.Value is null)
            {
                continue;
            }

            foreach (var conditionKv in questKv.Value)
            {
                var conditionKey = Normalize(conditionKv.Key);
                if (conditionKey is null)
                {
                    continue;
                }

                var resolvedConditionId = Normalize(conditionKv.Value?.ConditionId) ?? conditionKey;
                targetConditions[conditionKey] = new QuestZoneCatalogFileConditionOccurrenceDto
                {
                    ConditionId = resolvedConditionId
                };
            }
        }
    }

    private static void CollectOverrideTargets(
        IDictionary<string, QuestZoneCatalogFileMapDto> overrideMaps,
        HashSet<string> globalZones,
        List<(string ZoneId, string QuestId, string ConditionId)> scopedOccurrences)
    {
        foreach (var mapKv in overrideMaps)
        {
            if (mapKv.Value is null)
            {
                continue;
            }

            foreach (var typeKv in mapKv.Value)
            {
                if (typeKv.Value is null)
                {
                    continue;
                }

                foreach (var zoneKv in typeKv.Value)
                {
                    var zoneId = Normalize(zoneKv.Key);
                    if (zoneId is null)
                    {
                        continue;
                    }

                    var quests = zoneKv.Value?.Quests;
                    if (quests is null || quests.Count == 0)
                    {
                        globalZones.Add(zoneId);
                        continue;
                    }

                    foreach (var questKv in quests)
                    {
                        var questId = Normalize(questKv.Key);
                        if (questId is null || questKv.Value is null || questKv.Value.Count == 0)
                        {
                            globalZones.Add(zoneId);
                            continue;
                        }

                        foreach (var condKey in questKv.Value.Keys)
                        {
                            var normalizedCond = Normalize(condKey);
                            if (normalizedCond is not null)
                            {
                                scopedOccurrences.Add((zoneId, questId, normalizedCond));
                            }
                        }
                    }
                }
            }
        }
    }

    private static void RemoveOverriddenEntries(
        Dictionary<string, Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>> maps,
        HashSet<string> globalZones,
        List<(string ZoneId, string QuestId, string ConditionId)> scopedOccurrences)
    {
        if (globalZones.Count == 0 && scopedOccurrences.Count == 0)
        {
            return;
        }

        foreach (var mapBuckets in maps.Values)
        {
            foreach (var zoneBucket in mapBuckets.Values)
            {
                foreach (var globalZone in globalZones)
                {
                    zoneBucket.Remove(globalZone);
                }

                foreach (var (zoneId, questId, conditionId) in scopedOccurrences)
                {
                    if (!zoneBucket.TryGetValue(zoneId, out var zone) || zone.Quests is null)
                    {
                        continue;
                    }

                    if (!zone.Quests.TryGetValue(questId, out var conds))
                    {
                        continue;
                    }

                    conds.Remove(conditionId);
                    if (conds.Count == 0)
                    {
                        zone.Quests.Remove(questId);
                    }

                    if (zone.Quests.Count == 0)
                    {
                        zoneBucket.Remove(zoneId);
                    }
                }
            }
        }
    }

    private static void CopyUnassigned(
        IDictionary<string, QuestZoneCatalogFileUnassignedZoneDto> source,
        Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto> target)
    {
        foreach (var kv in source)
        {
            var zoneId = Normalize(kv.Key);
            if (zoneId is null || kv.Value is null)
            {
                continue;
            }

            if (!target.TryGetValue(zoneId, out var dst))
            {
                dst = new QuestZoneCatalogFileUnassignedZoneDto
                {
                    Type = Normalize(kv.Value.Type) ?? "unknown",
                    QuestItem = kv.Value.QuestItem
                };
                target[zoneId] = dst;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(kv.Value.Type) && string.Equals(dst.Type, "unknown", StringComparison.OrdinalIgnoreCase))
                {
                    dst.Type = kv.Value.Type.Trim();
                }

                if (kv.Value.QuestItem.HasValue)
                {
                    dst.QuestItem = kv.Value.QuestItem;
                }
            }

            if (kv.Value.Occurrences is null)
            {
                continue;
            }

            foreach (var occKv in kv.Value.Occurrences)
            {
                var occKey = Normalize(occKv.Key);
                if (occKey is null || occKv.Value is null)
                {
                    continue;
                }

                dst.Occurrences[occKey] = new QuestZoneCatalogFileOccurrenceDto
                {
                    QuestId = occKv.Value.QuestId ?? string.Empty,
                    ObjectiveId = occKv.Value.ObjectiveId ?? string.Empty,
                    SuggestedMaps = occKv.Value.SuggestedMaps?
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                };
            }
        }
    }

    private static ISet<string> CollectAllMappedZoneIds(
        Dictionary<string, Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>> maps)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var buckets in maps.Values)
        {
            foreach (var zones in buckets.Values)
            {
                foreach (var zoneKey in zones.Keys)
                {
                    result.Add(zoneKey);
                }
            }
        }

        return result;
    }

    private static QuestZoneCatalogFileZoneDto SortZone(QuestZoneCatalogFileZoneDto zone)
    {
        Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? sortedQuests = null;
        if (zone.Quests is not null && zone.Quests.Count > 0)
        {
            sortedQuests = new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var questKey in zone.Quests.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var rawConds = zone.Quests[questKey];
                var sortedConds = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var condKey in rawConds.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                {
                    var condVal = rawConds[condKey];
                    sortedConds[condKey] = new QuestZoneCatalogFileConditionOccurrenceDto
                    {
                        ConditionId = string.IsNullOrWhiteSpace(condVal?.ConditionId) ? condKey : condVal.ConditionId
                    };
                }

                sortedQuests[questKey] = sortedConds;
            }
        }

        return new QuestZoneCatalogFileZoneDto
        {
            QuestItem = zone.QuestItem,
            Quests = sortedQuests
        };
    }

    private static QuestZoneCatalogFileUnassignedZoneDto SortUnassignedZone(QuestZoneCatalogFileUnassignedZoneDto zone)
    {
        var sortedOccurrences = new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var occKey in zone.Occurrences.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var occ = zone.Occurrences[occKey];
            sortedOccurrences[occKey] = new QuestZoneCatalogFileOccurrenceDto
            {
                QuestId = occ.QuestId,
                ObjectiveId = occ.ObjectiveId,
                SuggestedMaps = occ.SuggestedMaps is { Count: > 0 }
                    ? occ.SuggestedMaps.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList()
                    : null
            };
        }

        return new QuestZoneCatalogFileUnassignedZoneDto
        {
            Type = zone.Type,
            QuestItem = zone.QuestItem,
            Occurrences = sortedOccurrences
        };
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
