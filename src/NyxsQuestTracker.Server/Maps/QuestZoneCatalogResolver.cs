using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Owns catalog-backed zone lookup and map-resolution behavior.
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogResolver
{
    public string? TryResolveMapId(QuestZoneCatalogFileDto catalog, string zoneId)
    {
        var candidates = ResolveCandidates(catalog, zoneId, questId: null, conditionId: null);
        return candidates.Count == 1 ? candidates[0] : null;
    }

    public IReadOnlyList<string> TryResolveMapIds(QuestZoneCatalogFileDto catalog, string zoneId)
    {
        return ResolveCandidates(catalog, zoneId, questId: null, conditionId: null);
    }

    public string? TryResolveMapId(QuestZoneCatalogFileDto catalog, string zoneId, string questId, string conditionId)
    {
        var candidates = ResolveCandidates(catalog, zoneId, questId, conditionId);
        return candidates.Count == 1 ? candidates[0] : null;
    }

    public IReadOnlyList<string> TryResolveMapIds(QuestZoneCatalogFileDto catalog, string zoneId, string questId, string conditionId)
    {
        return ResolveCandidates(catalog, zoneId, questId, conditionId);
    }

    public string DeriveZoneTypeFromConditionType(string? conditionType)
    {
        var t = Normalize(conditionType);
        if (t is null)
        {
            return "unknown";
        }

        return t switch
        {
            "PlaceBeacon" or "LeaveItemAtLocation" or "PlaceItem" => "item",
            "VisitPlace" => "visit",
            "InZone" or "ConditionZone" or "ConditionInZone" => "zone",
            "LaunchFlare" => "flare",
            "ExitName" or "ExitStatus" => "extract",
            _ => "unknown"
        };
    }

    private static IReadOnlyList<string> ResolveCandidates(
        QuestZoneCatalogFileDto? catalog,
        string? zoneId,
        string? questId,
        string? conditionId)
    {
        var normalizedZoneId = Normalize(zoneId);
        if (catalog is null || normalizedZoneId is null || catalog.Maps is null || catalog.Maps.Count == 0)
        {
            return Array.Empty<string>();
        }

        var normalizedQuestId = Normalize(questId);
        var normalizedConditionId = Normalize(conditionId);
        var useOccurrenceScope = normalizedQuestId is not null && normalizedConditionId is not null;

        var results = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mapKv in catalog.Maps)
        {
            var mapId = Normalize(mapKv.Key);
            if (mapId is null)
            {
                continue;
            }

            var matched = useOccurrenceScope
                ? MapContainsZoneOccurrence(mapKv.Value, normalizedZoneId, normalizedQuestId!, normalizedConditionId!)
                : MapContainsZoneId(mapKv.Value, normalizedZoneId);

            if (matched)
            {
                results.Add(mapId);
            }
        }

        return results.Count == 0 ? Array.Empty<string>() : new List<string>(results);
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

    private static bool MapContainsZoneId(QuestZoneCatalogFileMapDto? map, string zoneId)
    {
        if (map is null || map.Count == 0)
        {
            return false;
        }

        foreach (var bucketKv in map)
        {
            var bucket = bucketKv.Value;
            if (bucket is null || bucket.Count == 0)
            {
                continue;
            }

            foreach (var zoneKv in bucket)
            {
                if (Normalize(zoneKv.Key) is string candidateZoneId
                    && string.Equals(candidateZoneId, zoneId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MapContainsZoneOccurrence(
        QuestZoneCatalogFileMapDto? map,
        string zoneId,
        string questId,
        string conditionId)
    {
        if (map is null || map.Count == 0)
        {
            return false;
        }

        foreach (var bucketKv in map)
        {
            var bucket = bucketKv.Value;
            if (bucket is null || bucket.Count == 0)
            {
                continue;
            }

            foreach (var zoneKv in bucket)
            {
                if (Normalize(zoneKv.Key) is not string candidateZoneId
                    || !string.Equals(candidateZoneId, zoneId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var zone = zoneKv.Value;
                if (zone?.Quests is null || zone.Quests.Count == 0)
                {
                    continue;
                }

                foreach (var questKv in zone.Quests)
                {
                    if (Normalize(questKv.Key) is not string candidateQuestId
                        || !string.Equals(candidateQuestId, questId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var conditions = questKv.Value;
                    if (conditions is null || conditions.Count == 0)
                    {
                        continue;
                    }

                    foreach (var conditionKv in conditions)
                    {
                        if (Normalize(conditionKv.Key) is string candidateConditionId
                            && string.Equals(candidateConditionId, conditionId, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }
}
