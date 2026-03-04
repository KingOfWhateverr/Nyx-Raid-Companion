using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Response returned by <c>/questboard/api/v1/index</c>.
/// </summary>
/// <param name="ApiVersion">API contract version for this response shape.</param>
/// <param name="IndexVersion">
/// Stable version identifier for this index content. This changes only when the underlying
/// quest/objective data changes.
/// </param>
/// <param name="GeneratedAtUtc">ISO-8601 UTC timestamp.</param>
/// <param name="BuildDurationMs">Time spent generating this index (milliseconds).</param>
/// <param name="Stats">Aggregate counts across all returned quests/objectives.</param>
/// <param name="Quests">Quest entries.</param>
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
/// <param name="QuestId">Stable quest identifier.</param>
/// <param name="NameLocaleKey">Quest name locale key as stored in the DB (e.g., "&lt;questId&gt; name").</param>
/// <param name="Name">Best-effort resolved display name for the quest.</param>
/// <param name="TraderId">Trader identifier that owns the quest.</param>
/// <param name="TraderName">Best-effort resolved trader display name.</param>
/// <param name="DbLocation">Raw DB location field when present.</param>
/// <param name="DisplayLocation">Derived quest location for UI display.</param>
/// <param name="MinLevel">Minimum player level required to start the quest when known; otherwise null.</param>
/// <param name="RequiredSide">Required PMC side (e.g., "Bear", "Usec", "Any").</param>
/// <param name="AcceptDelaySecondsMin">Minimum accept delay in seconds when present.</param>
/// <param name="AcceptDelaySecondsMax">Maximum accept delay in seconds when present.</param>
/// <param name="Rewards">Quest success rewards (best-effort, includes derived unlock rewards where possible).</param>
/// <param name="Links">Quest-to-quest relationship edges.</param>
/// <param name="Status">Quest status (0-9). Defaults to 0 during index build until profile sync is implemented.</param>
/// <param name="ObjectiveRootCount">Number of objective roots.</param>
/// <param name="ObjectiveLeafCount">Number of objective leaves.</param>
/// <param name="Objectives">Flattened success objectives.</param>
/// <param name="FailObjectives">Flattened fail objectives.</param>
public sealed record QuestIndexQuestDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("nameLocaleKey")] string? NameLocaleKey,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("traderId")] string? TraderId,
    [property: JsonPropertyName("traderName")] string? TraderName,
    [property: JsonPropertyName("dbLocation")] string? DbLocation,
    [property: JsonPropertyName("displayLocation")] QuestDisplayLocationDto DisplayLocation,
    [property: JsonPropertyName("minLevel")] int? MinLevel,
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
    [property: JsonPropertyName("failObjectives")] IReadOnlyList<QuestIndexObjectiveDto> FailObjectives
);


/// <summary>
/// Derived quest location for UI display.
/// </summary>
/// <param name="Kind">Either <c>"AnyLocation"</c> or <c>"Map"</c>.</param>
/// <param name="Map">Concrete map reference when <paramref name="Kind"/> is <c>"Map"</c>.</param>
public sealed record QuestDisplayLocationDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("map")] MapRefDto? Map = null
);

/// <summary>
/// A relationship between this quest and another quest, derived from conditions.
/// </summary>
/// <param name="Kind">
/// Link kind:
/// <list type="bullet">
/// <item><description><c>"Prerequisite"</c>: required for start/unlock (from <c>AvailableForStart</c>).</description></item>
/// <item><description><c>"FailsWhenTargetStatus"</c>: this quest fails when the target quest enters one of <paramref name="TargetStatuses"/> (from <c>Fail</c>).</description></item>
/// </list>
/// </param>
/// <param name="TargetQuestId">Other quest identifier referenced by the condition.</param>
/// <param name="TargetStatuses">
/// Optional allowed/expected statuses on the target quest (SPT stores quest status as ints).
/// </param>
public sealed record QuestLinkDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("targetQuestId")] string TargetQuestId,
    [property: JsonPropertyName("targetStatuses")] IReadOnlyList<int>? TargetStatuses = null
);

/// <summary>
/// One objective root (one element from <c>AvailableForFinish</c>) plus its flattened leaf conditions.
/// </summary>
public sealed record QuestIndexObjectiveDto(
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("rootConditionType")] string? RootConditionType,
    [property: JsonPropertyName("leaves")] IReadOnlyList<QuestIndexObjectiveLeafDto> Leaves
);

/// <summary>
/// A flattened “leaf” objective condition (one terminal condition node after flattening).
/// </summary>
/// <param name="ObjectiveId">Stable objective identifier (<c>{QuestId}:{ConditionId}</c>).</param>
/// <param name="ConditionId">Condition identifier string from the raw JSON (may be synthetic).</param>
/// <param name="ConditionGuid">Best-effort GUID for the condition (resolved or synthetic).</param>
/// <param name="MissingConditionGuid">True when no GUID was present in the source payload.</param>
/// <param name="ConditionType">Condition type string.</param>
/// <param name="Depth">Tree depth for diagnostics.</param>
/// <param name="Path">Stable structural path for diagnostics.</param>
/// <param name="ObjectiveLocaleKey">Locale key for this objective's description text.</param>
/// <param name="ZoneId">Best-effort zoneId hint.</param>
/// <param name="LocationId">Best-effort locationId hint.</param>
/// <param name="Target">Best-effort target hint.</param>
/// <param name="ExitName">Best-effort extract/exit name hint.</param>
/// <param name="ObjectiveText">Best-effort resolved objective text.</param>
/// <param name="RequiredItems">Optional item requirements associated with this objective condition.</param>
/// <param name="Resolution">Resolution metadata for clients.</param>
/// <param name="Map">Resolved map reference when available.</param>
/// <param name="ConditionIndex">Optional condition index from source structures.</param>
/// <param name="ParentId">Optional parent condition identifier when known.</param>
/// <param name="VisibilityConditionTargets">Optional visibility condition target quest ids.</param>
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
/// One item requirement attached to a specific objective condition.
/// </summary>
/// <param name="TargetItemTpls">
/// One or more item template IDs that can satisfy this requirement.
/// When multiple templates are present, the requirement should be interpreted as "choose one".
/// </param>
/// <param name="TargetItemLabels">
/// Best-effort display labels aligned 1:1 with <paramref name="TargetItemTpls"/>.
/// Servers may populate this from SPT locale data; clients should tolerate null.
/// </param>
/// <param name="Quantity">Required quantity for this objective.</param>
/// <param name="FoundInRaid">Whether the items must be found-in-raid.</param>
/// <param name="TargetMatch">Either <c>"Exact"</c> or <c>"AnyOf"</c>.</param>
/// <param name="IsQuestItem">Whether the target items are marked as quest items when known.</param>
public sealed record QuestItemRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("targetItemLabels")] IReadOnlyList<string>? TargetItemLabels,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("targetMatch")] string TargetMatch,
    [property: JsonPropertyName("isQuestItem")] bool? IsQuestItem = null
);

