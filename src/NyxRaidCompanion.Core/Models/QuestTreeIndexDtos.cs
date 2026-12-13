using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record QuestTreeIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] QuestTreeIndexStatsDto Stats,
    [property: JsonPropertyName("traders")] IReadOnlyList<QuestTreeTraderDto> Traders
);

public sealed record QuestTreeIndexStatsDto
{
    [JsonPropertyName("traderCount")]
    public int TraderCount { get; init; }

    [JsonPropertyName("questCount")]
    public int QuestCount { get; init; }

    [JsonPropertyName("leafCount")]
    public int LeafCount { get; init; }

    [JsonPropertyName("unresolvedLeafCount")]
    public int UnresolvedLeafCount { get; init; }

    [JsonConstructor]
    public QuestTreeIndexStatsDto(int traderCount, int questCount, int leafCount, int unresolvedLeafCount)
    {
        TraderCount = traderCount;
        QuestCount = questCount;
        LeafCount = leafCount;
        UnresolvedLeafCount = unresolvedLeafCount;
    }
}

public sealed record QuestTreeTraderDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestBranchDto> Quests
);

public sealed record QuestBranchDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("minLevel")] int? MinLevel,
    [property: JsonPropertyName("requiredSide")] string RequiredSide,
    [property: JsonPropertyName("prerequisiteQuestIds")] IReadOnlyList<string> PrerequisiteQuestIds,
    [property: JsonPropertyName("startRequirements")] IReadOnlyList<QuestStartRequirementDto> StartRequirements,
    [property: JsonPropertyName("rewards")] IReadOnlyList<QuestRewardDto> Rewards,
    [property: JsonPropertyName("startingItems")] IReadOnlyList<QuestRewardDto> StartingItems,
    [property: JsonPropertyName("failRewards")] IReadOnlyList<QuestRewardDto> FailRewards,
    [property: JsonPropertyName("completionState")] string CompletionState,
    [property: JsonPropertyName("acceptDelaySecondsMin")] int? AcceptDelaySecondsMin,
    [property: JsonPropertyName("acceptDelaySecondsMax")] int? AcceptDelaySecondsMax,
    [property: JsonPropertyName("leadsTo")] IReadOnlyList<QuestLinkDtoV2> LeadsTo,
    [property: JsonPropertyName("unlockedBy")] IReadOnlyList<QuestLinkDtoV2> UnlockedBy,
    [property: JsonPropertyName("linkedOtherTraderQuests")] IReadOnlyList<QuestLinkDtoV2> LinkedOtherTraderQuests,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestConditionNodeDto> Objectives,
    [property: JsonPropertyName("failConditions")] IReadOnlyList<QuestConditionNodeDto> FailConditions,
    [property: JsonPropertyName("failRules")] IReadOnlyList<QuestFailRuleDto> FailRules,
    [property: JsonPropertyName("event")] QuestEventMetadataDto? Event = null,
    [property: JsonPropertyName("isModded"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsModded = false,
    [property: JsonPropertyName("requiredKeys"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<QuestKeyRequirementDto>? RequiredKeys = null
);

public sealed record QuestConditionNodeDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("map")] MapRefDto? Map,
    [property: JsonPropertyName("questType")] string? QuestType,
    [property: JsonPropertyName("targetQuestId")] string? TargetQuestId,
    [property: JsonPropertyName("conditionText")] string? ConditionText,
    [property: JsonPropertyName("requiredCount")] int? RequiredCount,
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<QuestItemRequirementDto>? RequiredItems,
    [property: JsonPropertyName("completionState")] string CompletionState,
    [property: JsonPropertyName("conditionIndex")] int? ConditionIndex,
    [property: JsonPropertyName("parentId")] string? ParentId,
    [property: JsonPropertyName("visibilityConditionTargets")] IReadOnlyList<string> VisibilityConditionTargets,
    [property: JsonPropertyName("children")] List<QuestConditionNodeDto> Children,
    [property: JsonPropertyName("weaponAssembly")] QuestWeaponAssemblyRequirementDto? WeaponAssembly = null,
    [property: JsonPropertyName("raidConstraints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestRaidConstraintsDto? RaidConstraints = null,
    [property: JsonPropertyName("exitName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExitName = null
);

public sealed record QuestLinkDtoV2
{
    [JsonPropertyName("trigger")]
    public string Trigger { get; init; }

    [JsonPropertyName("sourceQuestId")]
    public string SourceQuestId { get; init; }

    [JsonPropertyName("targetQuestId")]
    public string TargetQuestId { get; init; }

    [JsonPropertyName("targetTraderId")]
    public string? TargetTraderId { get; init; }

    [JsonPropertyName("targetStatuses")]
    public IReadOnlyList<int>? TargetStatuses { get; init; }

    [JsonPropertyName("availableAfterSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AvailableAfterSeconds { get; init; }

    [JsonConstructor]
    public QuestLinkDtoV2(
        string trigger,
        string sourceQuestId,
        string targetQuestId,
        string? targetTraderId,
        IReadOnlyList<int>? targetStatuses,
        int? availableAfterSeconds = null)
    {
        Trigger = trigger;
        SourceQuestId = sourceQuestId;
        TargetQuestId = targetQuestId;
        TargetTraderId = targetTraderId;
        TargetStatuses = targetStatuses;
        AvailableAfterSeconds = availableAfterSeconds;
    }
}

public sealed record QuestRewardDto
{
    [JsonPropertyName("type")]
    public string Type { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("amount")]
    public int? Amount { get; init; }

    [JsonPropertyName("sourceItemTpl")]
    public string? SourceItemTpl { get; init; }

    [JsonPropertyName("stage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Stage { get; init; }

    [JsonPropertyName("targetTraderId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetTraderId { get; init; }

    [JsonPropertyName("standingDelta")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StandingDelta { get; init; }

    [JsonConstructor]
    public QuestRewardDto(
        string type,
        string? label,
        int? amount,
        string? sourceItemTpl = null,
        string? stage = null,
        string? targetTraderId = null,
        double? standingDelta = null)
    {
        Type = type;
        Label = label;
        Amount = amount;
        SourceItemTpl = sourceItemTpl;
        Stage = stage;
        TargetTraderId = targetTraderId;
        StandingDelta = standingDelta;
    }
}
