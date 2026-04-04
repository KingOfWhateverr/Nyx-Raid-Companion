using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Response returned by <c>/questboard/api/v1/index</c>.
/// </summary>
public sealed record QuestIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] QuestIndexStatsDto Stats,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestIndexQuestDto> Quests
);

/// <summary>
/// Aggregate counts across the generated index.
/// </summary>
public sealed record QuestIndexStatsDto(
    [property: JsonPropertyName("questCount")] int QuestCount,
    [property: JsonPropertyName("objectiveRootCount")] int ObjectiveRootCount,
    [property: JsonPropertyName("objectiveLeafCount")] int ObjectiveLeafCount,
    [property: JsonPropertyName("mapResolvedLeafCount")] int MapResolvedLeafCount = 0,
    [property: JsonPropertyName("mapUnresolvedLeafCount")] int MapUnresolvedLeafCount = 0,
    [property: JsonPropertyName("mapResolvedByLocationIdCount")] int MapResolvedByLocationIdCount = 0,
    [property: JsonPropertyName("mapResolvedByZoneIdCount")] int MapResolvedByZoneIdCount = 0,
    [property: JsonPropertyName("mapResolvedByAliasCount")] int MapResolvedByAliasCount = 0,
    [property: JsonPropertyName("mapResolvedByTargetCount")] int MapResolvedByTargetCount = 0
);

/// <summary>
/// Minimal quest entry used by the index endpoint.
/// </summary>
public sealed record QuestIndexQuestDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("nameLocaleKey")] string? NameLocaleKey,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("traderId")] string? TraderId,
    [property: JsonPropertyName("traderName")] string? TraderName,
    [property: JsonPropertyName("dbLocation")] string? DbLocation,
    [property: JsonPropertyName("displayLocation")] QuestDisplayLocationDto DisplayLocation,
    [property: JsonPropertyName("minLevel")] int? MinLevel,
    [property: JsonPropertyName("startRequirements")] IReadOnlyList<QuestStartRequirementDto> StartRequirements,
    [property: JsonPropertyName("requiredSide")] string RequiredSide,
    [property: JsonPropertyName("acceptDelaySecondsMin")] int? AcceptDelaySecondsMin,
    [property: JsonPropertyName("acceptDelaySecondsMax")] int? AcceptDelaySecondsMax,
    [property: JsonPropertyName("rewards")] IReadOnlyList<QuestRewardDto> Rewards,
    [property: JsonPropertyName("startingItems")] IReadOnlyList<QuestRewardDto> StartingItems,
    [property: JsonPropertyName("failRewards")] IReadOnlyList<QuestRewardDto> FailRewards,
    [property: JsonPropertyName("links")] IReadOnlyList<QuestLinkDto> Links,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("objectiveRootCount")] int ObjectiveRootCount,
    [property: JsonPropertyName("objectiveLeafCount")] int ObjectiveLeafCount,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestIndexObjectiveDto> Objectives,
    [property: JsonPropertyName("failObjectives")] IReadOnlyList<QuestIndexObjectiveDto> FailObjectives,
    [property: JsonPropertyName("failRules")] IReadOnlyList<QuestFailRuleDto> FailRules
);

/// <summary>
/// Derived quest location for UI display.
/// </summary>
public sealed record QuestDisplayLocationDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("map")] MapRefDto? Map = null
);

/// <summary>
/// A quest-to-quest relationship derived from start or fail conditions.
/// </summary>
public sealed record QuestLinkDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("targetQuestId")] string TargetQuestId,
    [property: JsonPropertyName("targetStatuses")] IReadOnlyList<int>? TargetStatuses = null
);

/// <summary>
/// Normalized quest start requirement extracted from <c>conditions.AvailableForStart</c>.
/// </summary>
public sealed record QuestStartRequirementDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("compareMethod")] string? CompareMethod = null,
    [property: JsonPropertyName("value")] double? Value = null,
    [property: JsonPropertyName("questId")] string? QuestId = null,
    [property: JsonPropertyName("traderId")] string? TraderId = null,
    [property: JsonPropertyName("statuses")] IReadOnlyList<int>? Statuses = null,
    [property: JsonPropertyName("availableAfterSecondsMin")] int? AvailableAfterSecondsMin = null,
    [property: JsonPropertyName("availableAfterSecondsMax")] int? AvailableAfterSecondsMax = null
);

/// <summary>
/// One objective root plus its flattened leaf conditions.
/// </summary>
public sealed record QuestIndexObjectiveDto(
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("rootConditionType")] string? RootConditionType,
    [property: JsonPropertyName("leaves")] IReadOnlyList<QuestIndexObjectiveLeafDto> Leaves
);

/// <summary>
/// Flattened terminal condition node used for indexing, diagnostics, and UI rendering.
/// Synthetic ids and best-effort hints are expected here because the raw quest payloads are not uniform.
/// </summary>
public sealed record QuestIndexObjectiveLeafDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("conditionGuid")] string? ConditionGuid,
    [property: JsonPropertyName("missingConditionGuid")] bool MissingConditionGuid,
    [property: JsonPropertyName("conditionType")] string? ConditionType,
    [property: JsonPropertyName("depth")] int Depth,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("objectiveLocaleKey")] string? ObjectiveLocaleKey = null,
    [property: JsonPropertyName("zoneId")] string? ZoneId = null,
    [property: JsonPropertyName("locationId")] string? LocationId = null,
    [property: JsonPropertyName("target")] string? Target = null,
    [property: JsonPropertyName("exitName")] string? ExitName = null,
    [property: JsonPropertyName("botRoles")] IReadOnlyList<string>? BotRoles = null,
    [property: JsonPropertyName("objectiveText")] string? ObjectiveText = null,
    [property: JsonPropertyName("requiredCount")] int? RequiredCount = null,
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<QuestItemRequirementDto>? RequiredItems = null,
    [property: JsonPropertyName("resolution")] ObjectiveResolutionState Resolution = ObjectiveResolutionState.Unresolved,
    [property: JsonPropertyName("map")] MapRefDto? Map = null,
    [property: JsonPropertyName("conditionIndex")] int? ConditionIndex = null,
    [property: JsonPropertyName("parentId")] string? ParentId = null,
    [property: JsonPropertyName("visibilityConditionTargets")] IReadOnlyList<string>? VisibilityConditionTargets = null
);

/// <summary>
/// Item requirement attached to an objective condition.
/// Multiple target tpl values should be interpreted as an any-of match.
/// </summary>
public sealed record QuestItemRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("targetItemLabels")] IReadOnlyList<string>? TargetItemLabels,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("targetMatch")] string TargetMatch,
    [property: JsonPropertyName("isQuestItem")] bool? IsQuestItem = null
);
