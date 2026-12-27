using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record HideoutProgressResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("areas")] IReadOnlyList<HideoutAreaProgressDto> Areas,
    [property: JsonPropertyName("hideoutFirPolicy"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HideoutFirPolicy = null,
    [property: JsonPropertyName("craftRecipes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HideoutCraftRecipeDto>? CraftRecipes = null,
    [property: JsonPropertyName("activeCrafts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HideoutActiveCraftDto>? ActiveCrafts = null,
    [property: JsonPropertyName("generator"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HideoutGeneratorStatusDto? Generator = null);

public sealed record HideoutGeneratorStatusDto(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("isActive")] bool IsActive,
    [property: JsonPropertyName("fuelSlotsFilled")] int FuelSlotsFilled,
    [property: JsonPropertyName("fuelSlotsTotal")] int FuelSlotsTotal,
    [property: JsonPropertyName("fuelRemainingPercent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FuelRemainingPercent = null,
    [property: JsonPropertyName("fuelRemainingSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FuelRemainingSeconds = null);

public sealed record HideoutProgressVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record HideoutProgressUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("hideoutVersion")] string HideoutVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile);

public sealed record HideoutAreaProgressDto(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("currentLevel")] int CurrentLevel,
    [property: JsonPropertyName("maxLevel")] int MaxLevel,
    [property: JsonPropertyName("progress01")] double Progress01,
    [property: JsonPropertyName("isConstructing")] bool IsConstructing,
    [property: JsonPropertyName("currentStageDescription")] string CurrentStageDescription,
    [property: JsonPropertyName("nextStage")] HideoutNextStageDto? NextStage,
    [property: JsonPropertyName("upcomingStages")] IReadOnlyList<HideoutNextStageDto> UpcomingStages,
    [property: JsonPropertyName("completeTimeUnix"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CompleteTimeUnix = null,
    [property: JsonPropertyName("canUpgradeNow")] bool CanUpgradeNow = false);

public sealed record HideoutNextStageDto(
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("requirements")] IReadOnlyList<HideoutRequirementDto> Requirements,
    [property: JsonPropertyName("constructionTimeSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ConstructionTimeSeconds = null);

public sealed record HideoutRequirementDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("display")] string Display,
    [property: JsonPropertyName("required")] int? Required,
    [property: JsonPropertyName("current")] int? Current,
    [property: JsonPropertyName("isMet")] bool IsMet,
    [property: JsonPropertyName("requiresFoundInRaid")] bool RequiresFoundInRaid,
    [property: JsonPropertyName("templateId")] string? TemplateId = null,
    [property: JsonPropertyName("areaType"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AreaType = null);

public sealed record HideoutCraftIngredientDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("isTool")] bool IsTool,
    [property: JsonPropertyName("requiresFoundInRaid")] bool RequiresFoundInRaid,
    [property: JsonPropertyName("inStashCount")] int InStashCount,
    [property: JsonPropertyName("inActiveCraftCount"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int InActiveCraftCount = 0);

public sealed record HideoutCraftRecipeDto(
    [property: JsonPropertyName("recipeId")] string RecipeId,
    [property: JsonPropertyName("areaType")] int AreaType,
    [property: JsonPropertyName("areaName")] string AreaName,
    [property: JsonPropertyName("requiredAreaLevel")] int RequiredAreaLevel,
    [property: JsonPropertyName("endProductTpl")] string EndProductTpl,
    [property: JsonPropertyName("endProductLabel")] string EndProductLabel,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("productionTimeSeconds")] int ProductionTimeSeconds,
    [property: JsonPropertyName("requiredTaskIds")] IReadOnlyList<string> RequiredTaskIds,
    [property: JsonPropertyName("ingredients")] IReadOnlyList<HideoutCraftIngredientDto> Ingredients,
    [property: JsonPropertyName("isLocked"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsLocked = false,
    [property: JsonPropertyName("isUnlocked"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsUnlocked = false);

public sealed record HideoutActiveCraftDto(
    [property: JsonPropertyName("recipeId")] string RecipeId,
    [property: JsonPropertyName("areaType")] int? AreaType,
    [property: JsonPropertyName("areaName")] string AreaName,
    [property: JsonPropertyName("endProductTpl")] string? EndProductTpl,
    [property: JsonPropertyName("productLabel")] string ProductLabel,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("startTimestampUnix")] long? StartTimestampUnix,
    [property: JsonPropertyName("productionTimeSeconds")] int ProductionTimeSeconds,
    [property: JsonPropertyName("completeTimeUnix")] long? CompleteTimeUnix,
    [property: JsonPropertyName("isReadyToCollect")] bool IsReadyToCollect,
    [property: JsonPropertyName("isContinuous")] bool IsContinuous,
    [property: JsonPropertyName("isScavCase")] bool IsScavCase,
    [property: JsonPropertyName("isCultistCircle")] bool IsCultistCircle,
    [property: JsonPropertyName("isPaused"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsPaused = false,
    [property: JsonPropertyName("remainingSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemainingSeconds = null);
