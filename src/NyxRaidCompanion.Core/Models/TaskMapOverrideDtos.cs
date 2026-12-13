using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskMapOverrideFileDto
{
    [JsonPropertyName("version")]
    public int Version { get; init; } = RaidBoardVersions.Schemas.TaskMapOverrides;

    [JsonPropertyName("scopedOverrides")]
    public Dictionary<string, IReadOnlyList<string>> ScopedOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("tokenOverrides")]
    public Dictionary<string, IReadOnlyList<string>> TokenOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}
