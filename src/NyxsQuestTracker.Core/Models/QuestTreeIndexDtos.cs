using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Response returned by <c>/questboard/api/index</c> (tree format).
/// Traders are trees, quests are branches, and objectives are a nested condition tree.
/// </summary>
public sealed record QuestTreeIndexResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("buildDurationMs")] long BuildDurationMs,
    [property: JsonPropertyName("stats")] QuestTreeIndexStatsDto Stats,
    [property: JsonPropertyName("traders")] IReadOnlyList<QuestTreeTraderDto> Traders
);

/// <summary>
/// Summary statistics for the current quest tree index snapshot.
/// </summary>
public sealed record QuestTreeIndexStatsDto
{
    /// <summary>Number of distinct traders in the index.</summary>
    [JsonPropertyName("traderCount")]
    public int TraderCount { get; init; }

    /// <summary>Number of quests in the index.</summary>
    [JsonPropertyName("questCount")]
    public int QuestCount { get; init; }

    /// <summary>Number of condition nodes in the index.</summary>
    [JsonPropertyName("leafCount")]
    public int LeafCount { get; init; }

    /// <summary>Number of unresolved condition nodes.</summary>
    [JsonPropertyName("unresolvedLeafCount")]
    public int UnresolvedLeafCount { get; init; }

    /// <summary>Creates a stats DTO.</summary>
    [JsonConstructor]
    public QuestTreeIndexStatsDto(int traderCount, int questCount, int leafCount, int unresolvedLeafCount)
    {
        TraderCount = traderCount;
        QuestCount = questCount;
        LeafCount = leafCount;
        UnresolvedLeafCount = unresolvedLeafCount;
    }
}

/// <summary>
/// Trader node (tree).
/// </summary>
public sealed record QuestTreeTraderDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestBranchDto> Quests
);

/// <summary>
/// Quest node (branch).
/// </summary>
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
    [property: JsonPropertyName("failRules")] IReadOnlyList<QuestFailRuleDto> FailRules
);

/// <summary>
/// Condition node (objective tree).
/// </summary>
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
    [property: JsonPropertyName("children")] List<QuestConditionNodeDto> Children
);

/// <summary>
/// Represents a directed quest relationship edge (e.g. prerequisites or failure chains).
/// </summary>
public sealed record QuestLinkDtoV2
{
    /// <summary>Relationship trigger (e.g. "Prerequisite", "FailChain").</summary>
    [JsonPropertyName("trigger")]
    public string Trigger { get; init; }

    /// <summary>Source quest identifier.</summary>
    [JsonPropertyName("sourceQuestId")]
    public string SourceQuestId { get; init; }

    /// <summary>Target quest identifier.</summary>
    [JsonPropertyName("targetQuestId")]
    public string TargetQuestId { get; init; }

    /// <summary>Target trader identifier when the target quest is owned by a trader (optional).</summary>
    [JsonPropertyName("targetTraderId")]
    public string? TargetTraderId { get; init; }

    /// <summary>Optional status filter. When specified, the link applies only for the given status values.</summary>
    [JsonPropertyName("targetStatuses")]
    public IReadOnlyList<int>? TargetStatuses { get; init; }

    /// <summary>Creates a quest link DTO.</summary>
    [JsonConstructor]
    public QuestLinkDtoV2(string trigger, string sourceQuestId, string targetQuestId, string? targetTraderId, IReadOnlyList<int>? targetStatuses)
    {
        Trigger = trigger;
        SourceQuestId = sourceQuestId;
        TargetQuestId = targetQuestId;
        TargetTraderId = targetTraderId;
        TargetStatuses = targetStatuses;
    }
}

/// <summary>
/// Represents a reward entry as emitted by the index for UI consumption.
/// </summary>
public sealed record QuestRewardDto
{
    /// <summary>Reward type discriminator.</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; }

    /// <summary>Reward label (localized when possible).</summary>
    [JsonPropertyName("label")]
    public string? Label { get; init; }

    /// <summary>Optional numeric amount.</summary>
    [JsonPropertyName("amount")]
    public int? Amount { get; init; }

    /// <summary>Optional source item tpl for item-backed rewards.</summary>
    [JsonPropertyName("sourceItemTpl")]
    public string? SourceItemTpl { get; init; }

    /// <summary>Creates a reward DTO.</summary>
    [JsonConstructor]
    public QuestRewardDto(string type, string? label, int? amount, string? sourceItemTpl = null)
    {
        Type = type;
        Label = label;
        Amount = amount;
        SourceItemTpl = sourceItemTpl;
    }
}
