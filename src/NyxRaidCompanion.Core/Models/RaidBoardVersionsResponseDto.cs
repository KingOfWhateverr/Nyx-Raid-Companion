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
    [property: JsonPropertyName("achievementsVersion")] string AchievementsVersion,
    [property: JsonPropertyName("settingsVersion")] string SettingsVersion = "",
    [property: JsonPropertyName("inRaid")] bool InRaid = false,
    [property: JsonPropertyName("inRaidLocation")] string? InRaidLocation = null,
    [property: JsonPropertyName("inRaidCharacter")] string? InRaidCharacter = null,
    [property: JsonPropertyName("storyIndexVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StoryIndexVersion = null,
    [property: JsonPropertyName("storyStatusVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StoryStatusVersion = null,
    [property: JsonPropertyName("fikaRaid"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FikaRaidSquadDto? FikaRaid = null,
    [property: JsonPropertyName("squadVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SquadVersion = null
);
