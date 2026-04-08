using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed class QuestZoneCatalogFileDto
{
    public int Version { get; set; } = 6;

    public Dictionary<string, QuestZoneCatalogFileMapDto> Maps { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto> UnassignedZones { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

// Keys are zone types and values are per-type zone tables keyed by zone id.
public sealed class QuestZoneCatalogFileMapDto : Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>
{
    public QuestZoneCatalogFileMapDto()
        : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}

public sealed class QuestZoneCatalogFileZoneDto
{
    // Provenance is grouped by quest id and then condition id: mapId.zoneType.zoneId.questId.conditionId.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? Quests { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }
}

public sealed class QuestZoneCatalogFileConditionOccurrenceDto
{
    public string ConditionId { get; set; } = string.Empty;
}

public sealed class QuestZoneCatalogFileUnassignedZoneDto
{
    public string Type { get; set; } = "unknown";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }

    // Keyed by stable objective id: <QuestId>:<ConditionId>.
    public Dictionary<string, QuestZoneCatalogFileOccurrenceDto> Occurrences { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class QuestZoneCatalogFileOccurrenceDto
{
    public string QuestId { get; set; } = string.Empty;

    public string ObjectiveId { get; set; } = string.Empty;

    // Non-authoritative candidates derived from deterministic signals. Only written
    // when the zone is not already assigned under a concrete map.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SuggestedMaps { get; set; }
}
