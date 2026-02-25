using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Disk-backed quest zone catalog shipped with the mod and preserved at runtime.
/// </summary>
public sealed class QuestZoneCatalogFileDto
{
    /// <summary>Schema version for this file format.</summary>
    public int Version { get; set; } = 6;

    /// <summary>Assigned zones keyed by EFT location id.</summary>
    public Dictionary<string, QuestZoneCatalogFileMapDto> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zones not yet assigned to a single map (keyed by zone id).</summary>
    public Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto> UnassignedZones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Assigned zone collection for a specific map.
/// Keys are zone types and values are per-type zone tables keyed by zone id.
/// </summary>
public sealed class QuestZoneCatalogFileMapDto : Dictionary<string, Dictionary<string, QuestZoneCatalogFileZoneDto>>
{
    /// <summary>
    /// Initializes a case-insensitive map zone table keyed by zone type.
    /// </summary>
    public QuestZoneCatalogFileMapDto()
        : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}

/// <summary>Authoritative zone entry (under a concrete map).</summary>
public sealed class QuestZoneCatalogFileZoneDto
{
    /// <summary>
    /// Optional provenance grouped by quest id then condition id.
    /// Layout: mapId.zoneType.zoneId.questId.conditionId.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? Quests { get; set; }

    /// <summary>True when the token represents a quest item template id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }
}

/// <summary>Per-condition occurrence metadata for an assigned zone.</summary>
public sealed class QuestZoneCatalogFileConditionOccurrenceDto
{
    /// <summary>Condition identifier within the quest.</summary>
    public string ConditionId { get; set; } = string.Empty;
}

/// <summary>
/// Unassigned zone entry keyed by zone id.
/// Occurrences are keyed by objective/condition identity (&lt;QuestId&gt;:&lt;ConditionId&gt;).
/// </summary>
public sealed class QuestZoneCatalogFileUnassignedZoneDto
{
    /// <summary>Zone category (best-effort; used for diagnostics and curation).</summary>
    public string Type { get; set; } = "unknown";

    /// <summary>True when the token represents a quest item template id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }

    /// <summary>Provenance keyed by objective id.</summary>
    public Dictionary<string, QuestZoneCatalogFileOccurrenceDto> Occurrences { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// One observation of a zone token produced by a specific objective/condition.
/// </summary>
public sealed class QuestZoneCatalogFileOccurrenceDto
{
    /// <summary>Quest identifier that produced this occurrence.</summary>
    public string QuestId { get; set; } = string.Empty;

    /// <summary>Stable objective identifier (&lt;QuestId&gt;:&lt;ConditionId&gt;).</summary>
    public string ObjectiveId { get; set; } = string.Empty;

    /// <summary>
    /// Optional non-authoritative map candidates derived from deterministic signals.
    /// Only written for zones that are not already assigned under a map.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SuggestedMaps { get; set; }
}
