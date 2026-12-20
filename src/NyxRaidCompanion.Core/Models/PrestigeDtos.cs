using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record PrestigeConditionProgressDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("current")] double Current,
    [property: JsonPropertyName("required")] double Required,
    [property: JsonPropertyName("isMet")] bool IsMet);

public sealed record PrestigeTierDto(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("iconUrl")] string? IconUrl,
    [property: JsonPropertyName("conditions")] IReadOnlyList<PrestigeConditionProgressDto> Conditions,
    [property: JsonPropertyName("metCount")] int MetCount,
    [property: JsonPropertyName("totalCount")] int TotalCount);

public sealed record ProfilePrestigeSummaryDto(
    [property: JsonPropertyName("currentLevel")] int CurrentLevel,
    [property: JsonPropertyName("currentIconUrl")] string? CurrentIconUrl,
    [property: JsonPropertyName("nextTier")] PrestigeTierDto? NextTier,
    [property: JsonPropertyName("maxLevel")] int MaxLevel);
