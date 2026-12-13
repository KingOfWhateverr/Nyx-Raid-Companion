using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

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

// When multiple concrete maps remain valid, Ids and Names carry the remaining set.
public sealed record MapRefDto(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("source")] MapSource Source,
    [property: JsonPropertyName("ids")] IReadOnlyList<string>? Ids = null,
    [property: JsonPropertyName("names")] IReadOnlyList<string>? Names = null
);
