using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Indicates how an objective leaf's map was resolved.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MapSource
{
    Unresolved = 0,
    Resolved = 1,
    Unknown = 2,
    CatalogUnavailable = 3,

    // Deterministic sources in roughly increasing specificity.
    RuleBased = 4,
    LocationId = 5,
    ZoneId = 6,
    Target = 7,
    Alias = 8,
    LocaleHint = 9,
    ExitName = 10,
    SiblingInference = 11,
    MultipleMaps = 12,
    ObjectiveSequenceInference = 13,
}

/// <summary>
/// Client-facing map reference.
/// When multiple concrete maps remain valid, <see cref="Ids"/> and <see cref="Names"/> carry the set.
/// </summary>
public sealed record MapRefDto(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("source")] MapSource Source,
    [property: JsonPropertyName("ids")] IReadOnlyList<string>? Ids = null,
    [property: JsonPropertyName("names")] IReadOnlyList<string>? Names = null
);
