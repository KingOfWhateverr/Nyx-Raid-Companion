using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record QuestMapOverrideFileDto
{
    [JsonPropertyName("version")]
    public int Version { get; init; } = RaidBoardVersions.Schemas.QuestMapOverrides;

    [JsonPropertyName("scopedOverrides")]
    public Dictionary<string, IReadOnlyList<string>> ScopedOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("tokenOverrides")]
    public Dictionary<string, IReadOnlyList<string>> TokenOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}
