using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Disk-backed quest zone catalog shipped with the mod and preserved at runtime.
/// </summary>
public sealed class QuestZoneCatalogFileDto
{
    /// <summary>Catalog schema version.</summary>
    /// <summary>Schema version for this file format.</summary>
    public int Version { get; set; } = 4;

    /// <summary>Per-map zone tables keyed by map id.</summary>
    /// <summary>Assigned zones keyed by EFT location id.</summary>
    public Dictionary<string, QuestZoneCatalogFileMapDto> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zones that have not been assigned to a single map, keyed by zone id.</summary>
    /// <summary>Zones not yet assigned to a single map (keyed by zone id).</summary>
    public Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto> UnassignedZones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Per-map zone set stored under <see cref="QuestZoneCatalogFileDto.Maps"/>.</summary>
/// <summary>Assigned zone collection for a specific map.</summary>
public sealed class QuestZoneCatalogFileMapDto
{
    /// <summary>Zones keyed by zone id.</summary>
    /// <summary>Zone entries keyed by zone id.</summary>
    public Dictionary<string, QuestZoneCatalogFileZoneDto> Zones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Authoritative zone entry (under a concrete map).
/// </summary>
public sealed class QuestZoneCatalogFileZoneDto
{
    /// <summary>Zone category (best-effort; used for diagnostics and curation).</summary>
    /// <summary>Zone type hint (e.g., item, visit, zone, exit).</summary>
    /// <summary>Zone type hint (e.g., item, visit, zone, exit).</summary>
    public string Type { get; set; } = "unknown";

    /// <summary>True when the token represents a quest item template id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }

    /// <summary>
    /// Optional provenance: which objectives produced this zone token.
    /// This is not used for resolution; it exists to help curate and debug.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, QuestZoneCatalogFileOccurrenceDto>? Occurrences { get; set; }
}

/// <summary>
/// Unassigned zone entry keyed by zone id.
/// Occurrences are keyed by objective/condition identity (<see cref="QuestZoneCatalogFileOccurrenceDto.ObjectiveId" />).
/// </summary>
public sealed class QuestZoneCatalogFileUnassignedZoneDto
{
    /// <summary>Zone category (best-effort; used for diagnostics and curation).</summary>
    public string Type { get; set; } = "unknown";

    /// <summary>True when the token represents a quest item template id.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? QuestItem { get; set; }

    /// <summary>Observed occurrences keyed by objective id.</summary>
    /// <summary>Provenance keyed by objective id.</summary>
    public Dictionary<string, QuestZoneCatalogFileOccurrenceDto> Occurrences { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// One observation of a zone token produced by a specific objective/condition.
/// </summary>
public sealed class QuestZoneCatalogFileOccurrenceDto
{
    /// <summary>Quest identifier that produced this observation.</summary>
    /// <summary>Quest identifier that produced this occurrence.</summary>
    public string QuestId { get; set; } = string.Empty;

    /// <summary>Objective identifier (<c>{QuestId}:{ConditionId}</c>) that produced this observation.</summary>
    /// <summary>Stable objective identifier (<c>{QuestId}:{ConditionId}</c>).</summary>
    public string ObjectiveId { get; set; } = string.Empty;

    /// <summary>
    /// Optional non-authoritative map candidates derived from deterministic signals.
    /// Only written for zones that are not already assigned under a map.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SuggestedMaps { get; set; }
}
