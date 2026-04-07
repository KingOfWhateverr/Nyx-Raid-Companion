using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Holds the currently loaded file-backed quest-zone catalog snapshot.
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogFileService
{
    private readonly object _gate = new();
    private readonly QuestZoneCatalogRepository _repository;

    private QuestZoneCatalogFileDto _catalog = new();

    public QuestZoneCatalogFileService(QuestZoneCatalogRepository repository)
    {
        _repository = repository;
    }

    /// <summary>
    /// Loads the runtime catalog from disk.
    /// This method is safe to call multiple times and refreshes the in-memory snapshot.
    /// </summary>
    public void LoadOrCreate()
    {
        lock (_gate)
        {
            _catalog = _repository.LoadOrCreate();
        }
    }

    /// <summary>
    /// Gets a defensive copy of the current in-memory catalog.
    /// </summary>
    public QuestZoneCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return CloneCatalog(_catalog);
        }
    }

    /// <summary>
    /// Reads the current in-memory catalog snapshot under the service lock.
    /// </summary>
    internal TResult Read<TResult>(Func<QuestZoneCatalogFileDto, TResult> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        lock (_gate)
        {
            return reader(_catalog);
        }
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
