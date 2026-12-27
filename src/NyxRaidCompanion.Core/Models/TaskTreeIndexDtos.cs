using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskTreeIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] TaskTreeIndexStatsDto Stats,
    [property: JsonPropertyName("traders")] IReadOnlyList<TaskTreeTraderDto> Traders
);

public sealed record TaskTreeIndexStatsDto
{
    [JsonPropertyName("traderCount")]
    public int TraderCount { get; init; }

    [JsonPropertyName("taskCount")]
    public int TaskCount { get; init; }

    [JsonPropertyName("leafCount")]
    public int LeafCount { get; init; }

    [JsonPropertyName("unresolvedLeafCount")]
    public int UnresolvedLeafCount { get; init; }

    [JsonConstructor]
    public TaskTreeIndexStatsDto(int traderCount, int taskCount, int leafCount, int unresolvedLeafCount)
    {
        TraderCount = traderCount;
        TaskCount = taskCount;
        LeafCount = leafCount;
        UnresolvedLeafCount = unresolvedLeafCount;
    }
}

public sealed record TaskTreeTraderDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("tasks")] IReadOnlyList<TaskBranchDto> Tasks
);

public sealed record TaskBranchDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskName")] string TaskName,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("minLevel")] int? MinLevel,
    [property: JsonPropertyName("requiredSide")] string RequiredSide,
    [property: JsonPropertyName("prerequisiteTaskIds")] IReadOnlyList<string> PrerequisiteTaskIds,
    [property: JsonPropertyName("startRequirements")] IReadOnlyList<TaskStartRequirementDto> StartRequirements,
    [property: JsonPropertyName("rewards")] IReadOnlyList<TaskRewardDto> Rewards,
    [property: JsonPropertyName("startingItems")] IReadOnlyList<TaskRewardDto> StartingItems,
    [property: JsonPropertyName("failRewards")] IReadOnlyList<TaskRewardDto> FailRewards,
    [property: JsonPropertyName("completionState")] string CompletionState,
    [property: JsonPropertyName("acceptDelaySecondsMin")] int? AcceptDelaySecondsMin,
    [property: JsonPropertyName("acceptDelaySecondsMax")] int? AcceptDelaySecondsMax,
    [property: JsonPropertyName("leadsTo")] IReadOnlyList<TaskLinkDtoV2> LeadsTo,
    [property: JsonPropertyName("unlockedBy")] IReadOnlyList<TaskLinkDtoV2> UnlockedBy,
    [property: JsonPropertyName("linkedOtherTraderTasks")] IReadOnlyList<TaskLinkDtoV2> LinkedOtherTraderTasks,
    [property: JsonPropertyName("objectives")] IReadOnlyList<TaskConditionNodeDto> Objectives,
    [property: JsonPropertyName("failConditions")] IReadOnlyList<TaskConditionNodeDto> FailConditions,
    [property: JsonPropertyName("failRules")] IReadOnlyList<TaskFailRuleDto> FailRules,
    [property: JsonPropertyName("event")] TaskEventMetadataDto? Event = null,
    [property: JsonPropertyName("isModded"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsModded = false,
    [property: JsonPropertyName("requiredKeys"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskKeyRequirementDto>? RequiredKeys = null,
    [property: JsonPropertyName("description"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonPropertyName("taskType"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TaskType = null,
    [property: JsonPropertyName("chainId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChainId = null,
    [property: JsonPropertyName("chainName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChainName = null,
    [property: JsonPropertyName("storyImpacts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StorySideTaskImpactDto>? StoryImpacts = null,
    [property: JsonPropertyName("questPool"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskQuestPoolDto? QuestPool = null
);

public sealed record TaskConditionNodeDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("map")] MapRefDto? Map,
    [property: JsonPropertyName("taskType")] string? TaskType,
    [property: JsonPropertyName("targetTaskId")] string? TargetTaskId,
    [property: JsonPropertyName("conditionText")] string? ConditionText,
    [property: JsonPropertyName("requiredCount")] int? RequiredCount,
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<TaskItemRequirementDto>? RequiredItems,
    [property: JsonPropertyName("completionState")] string CompletionState,
    [property: JsonPropertyName("conditionIndex")] int? ConditionIndex,
    [property: JsonPropertyName("parentId")] string? ParentId,
    [property: JsonPropertyName("visibilityConditionTargets")] IReadOnlyList<string> VisibilityConditionTargets,
    [property: JsonPropertyName("children")] List<TaskConditionNodeDto> Children,
    [property: JsonPropertyName("weaponAssembly")] TaskWeaponAssemblyRequirementDto? WeaponAssembly = null,
    [property: JsonPropertyName("raidConstraints"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskRaidConstraintsDto? RaidConstraints = null,
    [property: JsonPropertyName("exitName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExitName = null,
    [property: JsonPropertyName("killTargets"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? KillTargets = null
);

public sealed record TaskLinkDtoV2
{
    [JsonPropertyName("trigger")]
    public string Trigger { get; init; }

    [JsonPropertyName("sourceTaskId")]
    public string SourceTaskId { get; init; }

    [JsonPropertyName("targetTaskId")]
    public string TargetTaskId { get; init; }

    [JsonPropertyName("targetTraderId")]
    public string? TargetTraderId { get; init; }

    [JsonPropertyName("targetStatuses")]
    public IReadOnlyList<int>? TargetStatuses { get; init; }

    [JsonPropertyName("availableAfterSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AvailableAfterSeconds { get; init; }

    [JsonPropertyName("availableAfterSecondsMax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AvailableAfterSecondsMax { get; init; }

    [JsonConstructor]
    public TaskLinkDtoV2(
        string trigger,
        string sourceTaskId,
        string targetTaskId,
        string? targetTraderId,
        IReadOnlyList<int>? targetStatuses,
        int? availableAfterSeconds = null,
        int? availableAfterSecondsMax = null)
    {
        Trigger = trigger;
        SourceTaskId = sourceTaskId;
        TargetTaskId = targetTaskId;
        TargetTraderId = targetTraderId;
        TargetStatuses = targetStatuses;
        AvailableAfterSeconds = availableAfterSeconds;
        AvailableAfterSecondsMax = availableAfterSecondsMax;
    }
}

public sealed record TaskRewardDto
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

    [JsonPropertyName("findInRaid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FindInRaid { get; init; }

    [JsonPropertyName("targetTaskId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TargetTaskId { get; init; }

    [JsonPropertyName("standingValue")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StandingValue { get; init; }

    [JsonConstructor]
    public TaskRewardDto(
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

public sealed record IndexBuildStateSnapshotDto(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("startedUtc")] string? StartedUtc,
    [property: JsonPropertyName("completedUtc")] string? CompletedUtc,
    [property: JsonPropertyName("lastError")] string? LastError);

public sealed record RaidBoardTraderDto(string TraderId, string Name, string Slug, int Order,
    string? AvatarUrl, IReadOnlyList<TraderLoyaltyThresholdDto> LoyaltyThresholds);

public sealed record RaidBoardMapDto(string MapId, string Name, int Order, string? BannerUrl,
    bool IsSynthetic, IReadOnlyList<MapExfilDto> Exfils);

public sealed record RaidBoardHandbookItemDto(string? Icon, string? IconUrl, double PriceRub);

public sealed record RaidBoardMetaDto(
    string ModVersion,
    string IndexVersion,
    string LocaleCode,
    IndexBuildStateSnapshotDto IndexState,
    string CollectorTaskId,
    int FleaMarketMinLevel,
    bool TraderPurchasesAreFoundInRaid,
    IReadOnlyList<long> PmcLevelCumulativeXp,
    IReadOnlyList<RaidBoardTraderDto> Traders,
    IReadOnlyList<RaidBoardMapDto> Maps,
    IReadOnlyList<string> SpecialItemTpls,
    IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> TraderOffers,
    IReadOnlyDictionary<string, RaidBoardHandbookItemDto> ItemHandbook)
{
    public bool TraderPurchasesAreFir => TraderPurchasesAreFoundInRaid;
    public double TarkovTimeAcceleration { get; init; } = 7;
    public IReadOnlyDictionary<string, IReadOnlyList<MapBossSpawnDto>>? MapBossSpawns { get; init; }
    public long ServerTimeUtcMs { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsFikaServer { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsRemoteClient { get; init; }
}
