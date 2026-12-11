using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record QuestMapOverrideFileDto
{
    [JsonPropertyName("version")]
    public int Version { get; init; } = QuestBoardVersions.Schemas.QuestMapOverrides;

    [JsonPropertyName("scopedOverrides")]
    public Dictionary<string, IReadOnlyList<string>> ScopedOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("tokenOverrides")]
    public Dictionary<string, IReadOnlyList<string>> TokenOverrides { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);
}
