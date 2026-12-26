using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] TaskIndexStatsDto Stats,
    [property: JsonPropertyName("tasks")] IReadOnlyList<TaskIndexTaskDto> Tasks
);

public sealed record TaskIndexStatsDto(
    [property: JsonPropertyName("taskCount")] int TaskCount,
    [property: JsonPropertyName("objectiveRootCount")] int ObjectiveRootCount,
    [property: JsonPropertyName("objectiveLeafCount")] int ObjectiveLeafCount,
    [property: JsonPropertyName("mapResolvedLeafCount")] int MapResolvedLeafCount = 0,
    [property: JsonPropertyName("mapUnresolvedLeafCount")] int MapUnresolvedLeafCount = 0,
    [property: JsonPropertyName("mapResolvedByLocationIdCount")] int MapResolvedByLocationIdCount = 0,
    [property: JsonPropertyName("mapResolvedByZoneIdCount")] int MapResolvedByZoneIdCount = 0,
    [property: JsonPropertyName("mapResolvedByAliasCount")] int MapResolvedByAliasCount = 0,
    [property: JsonPropertyName("mapResolvedByTargetCount")] int MapResolvedByTargetCount = 0
);

public sealed record TaskIndexTaskDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskName")] string TaskName,
    [property: JsonPropertyName("nameLocaleKey")] string? NameLocaleKey,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("traderId")] string? TraderId,
    [property: JsonPropertyName("traderName")] string? TraderName,
    [property: JsonPropertyName("dbLocation")] string? DbLocation,
    [property: JsonPropertyName("displayLocation")] TaskDisplayLocationDto DisplayLocation,
    [property: JsonPropertyName("minLevel")] int? MinLevel,
    [property: JsonPropertyName("startRequirements")] IReadOnlyList<TaskStartRequirementDto> StartRequirements,
    [property: JsonPropertyName("requiredSide")] string RequiredSide,
    [property: JsonPropertyName("acceptDelaySecondsMin")] int? AcceptDelaySecondsMin,
    [property: JsonPropertyName("acceptDelaySecondsMax")] int? AcceptDelaySecondsMax,
    [property: JsonPropertyName("rewards")] IReadOnlyList<TaskRewardDto> Rewards,
    [property: JsonPropertyName("startingItems")] IReadOnlyList<TaskRewardDto> StartingItems,
    [property: JsonPropertyName("failRewards")] IReadOnlyList<TaskRewardDto> FailRewards,
    [property: JsonPropertyName("links")] IReadOnlyList<TaskLinkDto> Links,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("objectiveRootCount")] int ObjectiveRootCount,
    [property: JsonPropertyName("objectiveLeafCount")] int ObjectiveLeafCount,
    [property: JsonPropertyName("objectives")] IReadOnlyList<TaskIndexObjectiveDto> Objectives,
    [property: JsonPropertyName("failObjectives")] IReadOnlyList<TaskIndexObjectiveDto> FailObjectives,
    [property: JsonPropertyName("failRules")] IReadOnlyList<TaskFailRuleDto> FailRules,
    [property: JsonPropertyName("event")] TaskEventMetadataDto? Event = null,
    [property: JsonPropertyName("isModded"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsModded = false,
    [property: JsonPropertyName("description"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonPropertyName("taskType"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TaskType = null,
    [property: JsonPropertyName("chainId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChainId = null,
    [property: JsonPropertyName("chainName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChainName = null,
    [property: JsonPropertyName("questPool"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskQuestPoolDto? QuestPool = null
);

public sealed record TaskQuestPoolDto(
    [property: JsonPropertyName("poolId")] string PoolId,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("waveThreshold")] int WaveThreshold,
    [property: JsonPropertyName("poolTaskCount")] int PoolTaskCount,
    [property: JsonPropertyName("isMember")] bool IsMember = true
);

public sealed record TaskDisplayLocationDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("map")] MapRefDto? Map = null
);

public sealed record TaskLinkDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("targetTaskId")] string TargetTaskId,
    [property: JsonPropertyName("targetStatuses")] IReadOnlyList<int>? TargetStatuses = null
);

public static class TaskExclusion
{
    public const string Kind = "TaskExclusion";

    public static bool IsExclusion(IReadOnlyList<int>? statuses)
        => statuses is { Count: > 0 } && statuses.All(static status => status is (int)TaskStatus.Locked or (int)TaskStatus.AvailableForStart);
}

public sealed record TaskStartRequirementDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("compareMethod")] string? CompareMethod = null,
    [property: JsonPropertyName("value")] double? Value = null,
    [property: JsonPropertyName("taskId")] string? TaskId = null,
    [property: JsonPropertyName("traderId")] string? TraderId = null,
    [property: JsonPropertyName("statuses")] IReadOnlyList<int>? Statuses = null,
    [property: JsonPropertyName("availableAfterSecondsMin")] int? AvailableAfterSecondsMin = null,
    [property: JsonPropertyName("availableAfterSecondsMax")] int? AvailableAfterSecondsMax = null,
    [property: JsonPropertyName("targetId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetId = null,
    [property: JsonPropertyName("label"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null
);

public sealed record TaskIndexObjectiveDto(
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("rootConditionType")] string? RootConditionType,
    [property: JsonPropertyName("leaves")] IReadOnlyList<TaskIndexObjectiveLeafDto> Leaves
);

// Synthetic ids and best-effort hints are expected here because the raw task payloads are not uniform.
public sealed record TaskIndexObjectiveLeafDto(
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
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<TaskItemRequirementDto>? RequiredItems = null,
    [property: JsonPropertyName("resolution")] ObjectiveResolutionState Resolution = ObjectiveResolutionState.Unresolved,
    [property: JsonPropertyName("map")] MapRefDto? Map = null,
    [property: JsonPropertyName("conditionIndex")] int? ConditionIndex = null,
    [property: JsonPropertyName("parentId")] string? ParentId = null,
    [property: JsonPropertyName("visibilityConditionTargets")] IReadOnlyList<string>? VisibilityConditionTargets = null,
    [property: JsonPropertyName("weaponAssembly")] TaskWeaponAssemblyRequirementDto? WeaponAssembly = null,
    [property: JsonPropertyName("raidConstraints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskRaidConstraintsDto? RaidConstraints = null,
    [property: JsonPropertyName("liveCondition"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskLiveConditionDto? LiveCondition = null
);

public sealed record TaskLiveConditionDto(
    [property: JsonPropertyName("targetId")] string? TargetId,
    [property: JsonPropertyName("value")] double? Value,
    [property: JsonPropertyName("compareMethod")] string? CompareMethod,
    [property: JsonPropertyName("taskStatuses")] IReadOnlyList<int>? TaskStatuses = null);

public sealed record TaskRaidConstraintsDto(
    [property: JsonPropertyName("daytimeFrom"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DaytimeFrom = null,
    [property: JsonPropertyName("daytimeTo"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DaytimeTo = null,
    [property: JsonPropertyName("weaponTpls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WeaponTpls = null,
    [property: JsonPropertyName("weaponLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WeaponLabels = null,
    [property: JsonPropertyName("weaponCategoryLabel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WeaponCategoryLabel = null,
    [property: JsonPropertyName("weaponModGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModGroups = null,
    [property: JsonPropertyName("weaponModGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModGroupLabels = null,
    [property: JsonPropertyName("equipmentGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentGroups = null,
    [property: JsonPropertyName("equipmentGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentGroupLabels = null,
    [property: JsonPropertyName("distance"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskNumericComparisonDto? Distance = null,
    [property: JsonPropertyName("weaponModExclusiveGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModExclusiveGroups = null,
    [property: JsonPropertyName("weaponModExclusiveGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModExclusiveGroupLabels = null,
    [property: JsonPropertyName("equipmentExclusiveGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentExclusiveGroups = null,
    [property: JsonPropertyName("equipmentExclusiveGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentExclusiveGroupLabels = null,
    [property: JsonPropertyName("bodyParts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? BodyParts = null,
    [property: JsonPropertyName("weaponCalibers"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WeaponCalibers = null,
    [property: JsonPropertyName("healthEffects"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<JsonElement>? HealthEffects = null,
    [property: JsonPropertyName("distanceMin"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskNumericComparisonDto? DistanceMin = null,
    [property: JsonPropertyName("distanceMax"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskNumericComparisonDto? DistanceMax = null,
    [property: JsonPropertyName("exitStatuses"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ExitStatuses = null,
    [property: JsonPropertyName("plantTimeSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? PlantTimeSeconds = null,
    [property: JsonPropertyName("oneSessionOnly"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OneSessionOnly = false
);

public sealed record TaskWeaponAssemblyRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("containsItemTpls")] IReadOnlyList<string> ContainsItemTpls,
    [property: JsonPropertyName("requiredCategoryIds")] IReadOnlyList<string> RequiredCategoryIds,
    [property: JsonPropertyName("durability")] TaskNumericComparisonDto? Durability,
    [property: JsonPropertyName("ergonomics")] TaskNumericComparisonDto? Ergonomics,
    [property: JsonPropertyName("recoil")] TaskNumericComparisonDto? Recoil,
    [property: JsonPropertyName("magazineCapacity")] TaskNumericComparisonDto? MagazineCapacity,
    [property: JsonPropertyName("weight")] TaskNumericComparisonDto? Weight,
    [property: JsonPropertyName("width")] TaskNumericComparisonDto? Width,
    [property: JsonPropertyName("height")] TaskNumericComparisonDto? Height,
    [property: JsonPropertyName("baseAccuracy")] TaskNumericComparisonDto? BaseAccuracy,
    [property: JsonPropertyName("effectiveDistance")] TaskNumericComparisonDto? EffectiveDistance,
    [property: JsonPropertyName("muzzleVelocity")] TaskNumericComparisonDto? MuzzleVelocity,
    [property: JsonPropertyName("emptyTacticalSlot")] TaskNumericComparisonDto? EmptyTacticalSlot,
    [property: JsonPropertyName("targetItemLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? TargetItemLabels = null,
    [property: JsonPropertyName("containsItemLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ContainsItemLabels = null,
    [property: JsonPropertyName("requiredCategoryLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? RequiredCategoryLabels = null);

public sealed record TaskNumericComparisonDto(
    [property: JsonPropertyName("compareMethod")] string CompareMethod,
    [property: JsonPropertyName("value")] double Value);

// Multiple target tpl values should be interpreted as an any-of match.
public sealed record TaskItemRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("targetItemLabels")] IReadOnlyList<string>? TargetItemLabels,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("targetMatch")] string TargetMatch,
    [property: JsonPropertyName("isTaskItem")] bool? IsTaskItem = null,
    [property: JsonPropertyName("dogtagLevel")] int? DogtagLevel = null,
    [property: JsonPropertyName("minDurability")] double? MinDurability = null,
    [property: JsonPropertyName("maxDurability")] double? MaxDurability = null,
    [property: JsonPropertyName("isEncoded")] bool? IsEncoded = null
);
