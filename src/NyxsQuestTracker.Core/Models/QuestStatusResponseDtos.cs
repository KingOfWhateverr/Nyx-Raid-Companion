using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// API payload for quest status snapshots.
/// </summary>
public sealed record QuestStatusResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("stats")] QuestStatusStatsDto Stats,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile,
    [property: JsonPropertyName("traders")] IReadOnlyList<QuestStatusTraderInfoDto> Traders,
    [property: JsonPropertyName("quests")] IReadOnlyList<QuestStatusQuestDto> Quests
);

/// <summary>
/// Aggregate counts for quest and objective status values.
/// </summary>
public sealed record QuestStatusStatsDto(
    [property: JsonPropertyName("questCount")] int QuestCount,
    [property: JsonPropertyName("objectiveCount")] int ObjectiveCount,
    [property: JsonPropertyName("completeObjectiveCount")] int CompleteObjectiveCount,
    [property: JsonPropertyName("inProgressObjectiveCount")] int InProgressObjectiveCount,
    [property: JsonPropertyName("unknownObjectiveCount")] int UnknownObjectiveCount
);

/// <summary>
/// Selected profile details included in status responses.
/// </summary>
public sealed record QuestStatusProfileDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level
);

/// <summary>
/// Trader progression details for the selected profile.
/// </summary>
public sealed record QuestStatusTraderInfoDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("salesSum")] double SalesSum,
    [property: JsonPropertyName("standing")] double Standing,
    [property: JsonPropertyName("nextResupply")] long NextResupply,
    [property: JsonPropertyName("unlocked")] bool Unlocked,
    [property: JsonPropertyName("disabled")] bool Disabled
);

/// <summary>
/// Per-quest status payload including completed condition ids and derived objective state.
/// </summary>
public sealed record QuestStatusQuestDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("status")] QuestStatus Status,
    [property: JsonPropertyName("completedConditionIds")] IReadOnlyList<string> CompletedConditionIds,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestStatusObjectiveDto> Objectives
);

/// <summary>
/// Objective-level status entry.
/// </summary>
public sealed record QuestStatusObjectiveDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("state")] ObjectiveProgressState State,
    [property: JsonPropertyName("progress")] QuestStatusObjectiveProgressDto? Progress,
    [property: JsonPropertyName("quantity")] QuestStatusObjectiveQuantityDto? Quantity
);

/// <summary>
/// Numeric progress payload for counter-based objectives.
/// </summary>
public sealed record QuestStatusObjectiveProgressDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required,
    [property: JsonPropertyName("percent")] int Percent
);

/// <summary>
/// Current/required quantity payload used by the tracker UI.
/// </summary>
public sealed record QuestStatusObjectiveQuantityDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required
);
