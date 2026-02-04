using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

#pragma warning disable CS1591

public sealed record QuestBoardProfilesResponseDto(
    [property: JsonPropertyName("selectedProfileId")] string SelectedProfileId,
    [property: JsonPropertyName("profiles")] IReadOnlyList<QuestBoardProfileSummaryDto> Profiles
);

public sealed record QuestBoardProfileSummaryDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level
);

#pragma warning restore CS1591
