using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Disk-backed quest zone catalog shipped with the mod and preserved at runtime.
/// </summary>
public sealed class QuestZoneCatalogFileDto
{
    public int Version { get; set; } = 6;

    /// <summary>
    /// Assigned zones keyed by EFT location id.
    /// </summary>
    public Dictionary<string, QuestZoneCatalogFileMapDto> Maps { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Zones still awaiting a single authoritative map assignment.
    /// </summary>
    public Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto> UnassignedZones { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Assigned zone collection for a specific map.
/// Keys are zone types and values are per-type zone tables keyed by zone id.
/// </summary>
public sealed class QuestZoneCatalogFileMapDto : Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>
{
    public QuestZoneCatalogFileMapDto()
        : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}

/// <summary>
/// Authoritative zone entry stored under a concrete map bucket.
/// </summary>
public sealed class QuestZoneCatalogFileZoneDto
{
    /// <summary>
    /// Optional provenance grouped by quest id then condition id.
    /// Layout: mapId.zoneType.zoneId.questId.conditionId.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? Quests { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }
}

public sealed class QuestZoneCatalogFileConditionOccurrenceDto
{
    public string ConditionId { get; set; } = string.Empty;
}

/// <summary>
/// Unassigned zone entry keyed by zone id.
/// </summary>
public sealed class QuestZoneCatalogFileUnassignedZoneDto
{
    public string Type { get; set; } = "unknown";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }

    /// <summary>
    /// Provenance keyed by objective id (<c>&lt;QuestId&gt;:&lt;ConditionId&gt;</c>).
    /// </summary>
    public Dictionary<string, QuestZoneCatalogFileOccurrenceDto> Occurrences { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// One observation of a zone token produced by a specific objective.
/// </summary>
public sealed class QuestZoneCatalogFileOccurrenceDto
{
    public string QuestId { get; set; } = string.Empty;

    /// <summary>
    /// Stable objective identifier (<c>&lt;QuestId&gt;:&lt;ConditionId&gt;</c>).
    /// </summary>
    public string ObjectiveId { get; set; } = string.Empty;

    /// <summary>
    /// Non-authoritative candidates derived from deterministic signals.
    /// Only written for zones that are not already assigned under a map.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SuggestedMaps { get; set; }
}
