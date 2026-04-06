using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Thread-safe wrapper over quest-zone catalog persistence and resolution.
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogFileService
{
    private readonly object _gate = new();
    private readonly QuestZoneCatalogRepository _repository;
    private readonly QuestZoneCatalogResolver _resolver;

    private QuestZoneCatalogFileDto _catalog = new();

    public QuestZoneCatalogFileService(
        QuestZoneCatalogRepository repository,
        QuestZoneCatalogResolver resolver)
    {
        _repository = repository;
        _resolver = resolver;
    }

    /// <summary>Gets a defensive copy of the current in-memory catalog.</summary>
    /// <remarks>
    /// The service retains snapshot cloning so downstream diagnostics or tooling can inspect catalog data
    /// without mutating the shared in-memory instance used for resolution.
    /// </remarks>
    public QuestZoneCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return CloneCatalog(_catalog);
        }
    }

    /// <summary>
    /// Loads the runtime catalog.
    /// This method is safe to call multiple times.
    /// </summary>
    public void LoadOrCreate()
    {
        lock (_gate)
        {
            _catalog = _repository.LoadOrCreate();
        }
    }

    /// <summary>
    /// Attempts to resolve a zone id to a single concrete map id.
    /// Returns <c>null</c> when the catalog has no match or when multiple maps still match.
    /// </summary>
    public string? TryResolveMapId(string zoneId)
    {
        lock (_gate)
        {
            return _resolver.TryResolveMapId(_catalog, zoneId);
        }
    }

    /// <summary>
    /// Returns every candidate map bucket that contains the supplied zone token.
    /// Use this when ambiguity itself is meaningful and should not be collapsed to failure.
    /// </summary>
    public IReadOnlyList<string> TryResolveMapIds(string zoneId)
    {
        lock (_gate)
        {
            return _resolver.TryResolveMapIds(_catalog, zoneId);
        }
    }

    /// <summary>
    /// Attempts to resolve a zone id using quest and condition provenance to break ties.
    /// This is mainly for reusable quest-item tpl tokens that can legitimately appear under multiple maps.
    /// </summary>
    public string? TryResolveMapId(string zoneId, string questId, string conditionId)
    {
        lock (_gate)
        {
            return _resolver.TryResolveMapId(_catalog, zoneId, questId, conditionId);
        }
    }

    /// <summary>
    /// Attempts to resolve a zone id to all candidate map ids using quest/condition provenance.
    /// </summary>
    public IReadOnlyList<string> TryResolveMapIds(string zoneId, string questId, string conditionId)
    {
        lock (_gate)
        {
            return _resolver.TryResolveMapIds(_catalog, zoneId, questId, conditionId);
        }
    }

    /// <summary>Derives a stable zone type hint from a quest condition type.</summary>
    public string DeriveZoneTypeFromConditionType(string? conditionType)
    {
        return _resolver.DeriveZoneTypeFromConditionType(conditionType);
    }

    private static QuestZoneCatalogFileDto CloneCatalog(QuestZoneCatalogFileDto src)
    {
        var dst = new QuestZoneCatalogFileDto
        {
            Version = src.Version,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase),
            UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var mapKv in src.Maps)
        {
            var map = mapKv.Value ?? new QuestZoneCatalogFileMapDto();
            var mapDto = new QuestZoneCatalogFileMapDto();

            foreach (var typeKv in map)
            {
                var bucket = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
                foreach (var zoneKv in typeKv.Value)
                {
                    var zone = zoneKv.Value ?? new QuestZoneCatalogFileZoneDto();
                    bucket[zoneKv.Key] = new QuestZoneCatalogFileZoneDto
                    {
                        QuestItem = zone.QuestItem,
                        Quests = CloneAssignedQuests(zone.Quests)
                    };
                }

                mapDto[typeKv.Key] = bucket;
            }

            dst.Maps[mapKv.Key] = mapDto;
        }

        foreach (var zoneKv in src.UnassignedZones)
        {
            var unassignedZone = zoneKv.Value ?? new QuestZoneCatalogFileUnassignedZoneDto();
            dst.UnassignedZones[zoneKv.Key] = new QuestZoneCatalogFileUnassignedZoneDto
            {
                Type = unassignedZone.Type ?? "unknown",
                QuestItem = unassignedZone.QuestItem,
                Occurrences = CloneOccurrences(unassignedZone.Occurrences)
            };
        }

        return dst;
    }

    private static Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? CloneAssignedQuests(
        IDictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? quests)
    {
        if (quests is null)
        {
            return null;
        }

        var cloned = new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var questKv in quests)
        {
            var conditions = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            if (questKv.Value is not null)
            {
                foreach (var conditionKv in questKv.Value)
                {
                    conditions[conditionKv.Key] = new QuestZoneCatalogFileConditionOccurrenceDto
                    {
                        ConditionId = conditionKv.Value?.ConditionId ?? conditionKv.Key
                    };
                }
            }

            cloned[questKv.Key] = conditions;
        }

        return cloned;
    }

    private static Dictionary<string, QuestZoneCatalogFileOccurrenceDto> CloneOccurrences(
        IDictionary<string, QuestZoneCatalogFileOccurrenceDto>? occurrences)
    {
        if (occurrences is null || occurrences.Count == 0)
        {
            return new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
        }

        var cloned = new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var occurrenceKv in occurrences)
        {
            var occurrence = occurrenceKv.Value ?? new QuestZoneCatalogFileOccurrenceDto();
            cloned[occurrenceKv.Key] = new QuestZoneCatalogFileOccurrenceDto
            {
                QuestId = occurrence.QuestId ?? string.Empty,
                ObjectiveId = occurrence.ObjectiveId ?? string.Empty,
                SuggestedMaps = CloneSuggestedMaps(occurrence.SuggestedMaps)
            };
        }

        return cloned;
    }

    private static List<string>? CloneSuggestedMaps(IReadOnlyCollection<string>? suggestedMaps)
    {
        if (suggestedMaps is null || suggestedMaps.Count == 0)
        {
            return null;
        }

        return suggestedMaps.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
