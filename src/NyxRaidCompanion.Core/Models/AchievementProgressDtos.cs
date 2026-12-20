using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record AchievementConditionProgressDto(
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("current")] double Current,
    [property: JsonPropertyName("target")] double Target,
    [property: JsonPropertyName("isComplete")] bool IsComplete,
    [property: JsonPropertyName("mapId")] string? MapId = null,
    [property: JsonPropertyName("mapName")] string? MapName = null);

public sealed record AchievementEntryDto(
    [property: JsonPropertyName("achievementId")] string AchievementId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("rarity")] string Rarity,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("hidden")] bool Hidden,
    [property: JsonPropertyName("isCustom")] bool IsCustom,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("imageUrl")] string? ImageUrl,
    [property: JsonPropertyName("isUnlocked")] bool IsUnlocked,
    [property: JsonPropertyName("unlockedAtUnix")] long? UnlockedAtUnix,
    [property: JsonPropertyName("progressPercent")] int ProgressPercent,
    [property: JsonPropertyName("showConditions")] bool ShowConditions,
    [property: JsonPropertyName("showProgress")] bool ShowProgress,
    [property: JsonPropertyName("progressBarEnabled")] bool ProgressBarEnabled,
    [property: JsonPropertyName("conditions")] IReadOnlyList<AchievementConditionProgressDto> Conditions,
    [property: JsonPropertyName("rewards")] IReadOnlyList<TaskRewardDto> Rewards,
    [property: JsonPropertyName("isUnobtainable")] bool IsUnobtainable = false);

public sealed record AchievementProgressSummaryDto(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("unlocked")] int Unlocked,
    [property: JsonPropertyName("commonTotal")] int CommonTotal,
    [property: JsonPropertyName("commonUnlocked")] int CommonUnlocked,
    [property: JsonPropertyName("rareTotal")] int RareTotal,
    [property: JsonPropertyName("rareUnlocked")] int RareUnlocked,
    [property: JsonPropertyName("legendaryTotal")] int LegendaryTotal,
    [property: JsonPropertyName("legendaryUnlocked")] int LegendaryUnlocked);

public sealed record AchievementProgressVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("achievementsVersion")] string AchievementsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record AchievementProgressUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("achievementsVersion")] string AchievementsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record AchievementProgressResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("achievementsVersion")] string AchievementsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("summary")] AchievementProgressSummaryDto Summary,
    [property: JsonPropertyName("achievements")] IReadOnlyList<AchievementEntryDto> Achievements);
