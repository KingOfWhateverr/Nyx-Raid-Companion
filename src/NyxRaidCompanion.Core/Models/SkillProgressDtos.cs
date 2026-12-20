using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record SkillProgressResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("skillsVersion")] string SkillsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("groups")] IReadOnlyList<SkillProgressGroupDto> Groups);

public sealed record SkillProgressVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("skillsVersion")] string SkillsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record SkillProgressUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("skillsVersion")] string SkillsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record SkillProgressGroupDto(
    [property: JsonPropertyName("skillId")] string SkillId,
    [property: JsonPropertyName("skillName")] string SkillName,
    [property: JsonPropertyName("currentXp")] int CurrentXp,
    [property: JsonPropertyName("currentLevel")] int CurrentLevel,
    [property: JsonPropertyName("currentLevelStartXp")] int CurrentLevelStartXp,
    [property: JsonPropertyName("nextLevelXp")] int NextLevelXp,
    [property: JsonPropertyName("isElite")] bool IsElite,
    [property: JsonPropertyName("requirements")] IReadOnlyList<SkillProgressTaskRequirementDto> Requirements);

public sealed record SkillProgressTaskRequirementDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskTitle")] string TaskTitle,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("requiredLevel")] int RequiredLevel,
    [property: JsonPropertyName("requiredTotalXp")] int RequiredTotalXp,
    [property: JsonPropertyName("conditionSection")] string ConditionSection);
