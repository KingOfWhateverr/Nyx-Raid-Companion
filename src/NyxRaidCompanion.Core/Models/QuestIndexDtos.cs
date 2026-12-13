using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record QuestIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] QuestIndexStatsDto Stats,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestIndexQuestDto> Quests
);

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
    [property: JsonPropertyName("failRules")] IReadOnlyList<QuestFailRuleDto> FailRules,
    [property: JsonPropertyName("event")] QuestEventMetadataDto? Event = null,
    [property: JsonPropertyName("isModded"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsModded = false
);

public sealed record QuestDisplayLocationDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("map")] MapRefDto? Map = null
);

public sealed record QuestLinkDto(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("targetQuestId")] string TargetQuestId,
    [property: JsonPropertyName("targetStatuses")] IReadOnlyList<int>? TargetStatuses = null
);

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

public sealed record QuestIndexObjectiveDto(
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("rootConditionType")] string? RootConditionType,
    [property: JsonPropertyName("leaves")] IReadOnlyList<QuestIndexObjectiveLeafDto> Leaves
);

// Synthetic ids and best-effort hints are expected here because the raw quest payloads are not uniform.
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
    [property: JsonPropertyName("visibilityConditionTargets")] IReadOnlyList<string>? VisibilityConditionTargets = null,
    [property: JsonPropertyName("weaponAssembly")] QuestWeaponAssemblyRequirementDto? WeaponAssembly = null,
    [property: JsonPropertyName("raidConstraints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestRaidConstraintsDto? RaidConstraints = null
);

public sealed record QuestRaidConstraintsDto(
    [property: JsonPropertyName("daytimeFrom"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DaytimeFrom = null,
    [property: JsonPropertyName("daytimeTo"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DaytimeTo = null,
    [property: JsonPropertyName("weaponTpls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WeaponTpls = null,
    [property: JsonPropertyName("weaponLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WeaponLabels = null,
    [property: JsonPropertyName("weaponModGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModGroups = null,
    [property: JsonPropertyName("weaponModGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModGroupLabels = null,
    [property: JsonPropertyName("equipmentGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentGroups = null,
    [property: JsonPropertyName("equipmentGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentGroupLabels = null,
    [property: JsonPropertyName("distance"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestNumericComparisonDto? Distance = null,
    [property: JsonPropertyName("weaponModExclusiveGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModExclusiveGroups = null,
    [property: JsonPropertyName("weaponModExclusiveGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? WeaponModExclusiveGroupLabels = null,
    [property: JsonPropertyName("equipmentExclusiveGroups"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentExclusiveGroups = null,
    [property: JsonPropertyName("equipmentExclusiveGroupLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<string>>? EquipmentExclusiveGroupLabels = null
);

public sealed record QuestWeaponAssemblyRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("containsItemTpls")] IReadOnlyList<string> ContainsItemTpls,
    [property: JsonPropertyName("requiredCategoryIds")] IReadOnlyList<string> RequiredCategoryIds,
    [property: JsonPropertyName("durability")] QuestNumericComparisonDto? Durability,
    [property: JsonPropertyName("ergonomics")] QuestNumericComparisonDto? Ergonomics,
    [property: JsonPropertyName("recoil")] QuestNumericComparisonDto? Recoil,
    [property: JsonPropertyName("magazineCapacity")] QuestNumericComparisonDto? MagazineCapacity,
    [property: JsonPropertyName("weight")] QuestNumericComparisonDto? Weight,
    [property: JsonPropertyName("width")] QuestNumericComparisonDto? Width,
    [property: JsonPropertyName("height")] QuestNumericComparisonDto? Height,
    [property: JsonPropertyName("baseAccuracy")] QuestNumericComparisonDto? BaseAccuracy,
    [property: JsonPropertyName("effectiveDistance")] QuestNumericComparisonDto? EffectiveDistance,
    [property: JsonPropertyName("muzzleVelocity")] QuestNumericComparisonDto? MuzzleVelocity,
    [property: JsonPropertyName("emptyTacticalSlot")] QuestNumericComparisonDto? EmptyTacticalSlot,
    [property: JsonPropertyName("targetItemLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? TargetItemLabels = null,
    [property: JsonPropertyName("containsItemLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ContainsItemLabels = null,
    [property: JsonPropertyName("requiredCategoryLabels"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? RequiredCategoryLabels = null);

public sealed record QuestNumericComparisonDto(
    [property: JsonPropertyName("compareMethod")] string CompareMethod,
    [property: JsonPropertyName("value")] double Value);

// Multiple target tpl values should be interpreted as an any-of match.
public sealed record QuestItemRequirementDto(
    [property: JsonPropertyName("targetItemTpls")] IReadOnlyList<string> TargetItemTpls,
    [property: JsonPropertyName("targetItemLabels")] IReadOnlyList<string>? TargetItemLabels,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("targetMatch")] string TargetMatch,
    [property: JsonPropertyName("isQuestItem")] bool? IsQuestItem = null,
    [property: JsonPropertyName("dogtagLevel")] int? DogtagLevel = null,
    [property: JsonPropertyName("minDurability")] double? MinDurability = null,
    [property: JsonPropertyName("maxDurability")] double? MaxDurability = null,
    [property: JsonPropertyName("isEncoded")] bool? IsEncoded = null
);
