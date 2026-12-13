using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record RaidBoardVersionsResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("skillsVersion")] string SkillsVersion,
    [property: JsonPropertyName("achievementsVersion")] string AchievementsVersion
);
