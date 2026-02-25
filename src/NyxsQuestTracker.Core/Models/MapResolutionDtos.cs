using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Indicates how an objective leaf's map was resolved.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MapSource
{
    /// <summary>
    /// No map could be resolved from available hints.
    /// </summary>
    Unresolved = 0,

    /// <summary>
    /// The condition type is known and the map was resolved, but the specific source is not tracked.
    /// </summary>
    Resolved = 1,

    /// <summary>
    /// The condition type is unknown to the flattener/assigner.
    /// </summary>
    Unknown = 2,

    /// <summary>
    /// Map catalog was unavailable when a resolution attempt was made.
    /// </summary>
    CatalogUnavailable = 3,

    /// <summary>
    /// A deterministic rule table mapped the objective to a synthetic or known map.
    /// </summary>
    RuleBased = 4,

    /// <summary>
    /// The objective carried an explicit locationId that mapped to a canonical map.
    /// </summary>
    LocationId = 5,

    /// <summary>
    /// The objective carried a zoneId that mapped via a zone catalog.
    /// </summary>
    ZoneId = 6,

    /// <summary>
    /// The objective carried a target value that mapped to a canonical map.
    /// </summary>
    Target = 7,

    /// <summary>
    /// A map alias (display name) mapped to a canonical map id.
    /// </summary>
    Alias = 8,

    /// <summary>
    /// A locale string contained an unambiguous map name hint.
    /// </summary>
    LocaleHint = 9,

    /// <summary>
    /// ExitName was mapped to a location via the quest-zones catalog.
    /// </summary>
    ExitName = 10,

    /// <summary>
    /// Map inferred from sibling conditions within the same objective.
    /// </summary>
    SiblingInference = 11,

    /// <summary>
    /// Multiple concrete maps were deterministically identified for the same leaf.
    /// </summary>
    MultipleMaps = 12,

    /// <summary>
    /// Map inferred from the nearest prior objective in the same quest that resolved to a single concrete map.
    /// </summary>
    ObjectiveSequenceInference = 13,
}

/// <summary>
/// Client-facing map reference.
/// </summary>
public sealed record MapRefDto(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("source")] MapSource Source,
    [property: JsonPropertyName("ids")] IReadOnlyList<string>? Ids = null,
    [property: JsonPropertyName("names")] IReadOnlyList<string>? Names = null
);
