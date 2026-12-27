using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record FikaSquadmateDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("isDead"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsDead = false,
    [property: JsonPropertyName("isTransiting"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsTransiting = false,
    [property: JsonPropertyName("isSpectator"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsSpectator = false
);

public sealed record FikaRaidSquadDto(
    [property: JsonPropertyName("isHeadless"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsHeadless = false,
    [property: JsonPropertyName("matchStatus"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchStatus = null,
    [property: JsonPropertyName("squadmates")] IReadOnlyList<FikaSquadmateDto> Squadmates = null!
);
