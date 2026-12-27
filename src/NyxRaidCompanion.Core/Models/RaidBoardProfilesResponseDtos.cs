using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record RaidBoardProfilesResponseDto(
    [property: JsonPropertyName("selectedProfileId")] string SelectedProfileId,
    [property: JsonPropertyName("profiles")] IReadOnlyList<RaidBoardProfileSummaryDto> Profiles
);

public sealed record RaidBoardProfileSummaryDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("isOnline"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsOnline = false,
    [property: JsonPropertyName("fikaPresence"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FikaPresence = null
);
