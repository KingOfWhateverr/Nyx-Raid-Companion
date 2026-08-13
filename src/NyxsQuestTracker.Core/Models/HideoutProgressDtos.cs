using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record HideoutProgressResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile,
    [property: JsonPropertyName("areas")] IReadOnlyList<HideoutAreaProgressDto> Areas);

public sealed record HideoutProgressVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile);

public sealed record HideoutProgressUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile);

public sealed record HideoutAreaProgressDto(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("currentLevel")] int CurrentLevel,
    [property: JsonPropertyName("maxLevel")] int MaxLevel,
    [property: JsonPropertyName("progress01")] double Progress01,
    [property: JsonPropertyName("isConstructing")] bool IsConstructing,
    [property: JsonPropertyName("currentStageDescription")] string CurrentStageDescription,
    [property: JsonPropertyName("nextStage")] HideoutNextStageDto? NextStage,
    [property: JsonPropertyName("upcomingStages")] IReadOnlyList<HideoutNextStageDto> UpcomingStages);

public sealed record HideoutNextStageDto(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("requirements")] IReadOnlyList<HideoutRequirementDto> Requirements);

public sealed record HideoutRequirementDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("display")] string Display,
    [property: JsonPropertyName("required")] int? Required,
    [property: JsonPropertyName("current")] int? Current,
    [property: JsonPropertyName("isMet")] bool IsMet,
    [property: JsonPropertyName("requiresFoundInRaid")] bool RequiresFoundInRaid,
    [property: JsonPropertyName("templateId")] string? TemplateId = null);
