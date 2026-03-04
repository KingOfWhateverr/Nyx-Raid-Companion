using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// API payload for quest status snapshots.
/// </summary>
/// <param name="ApiVersion">Status API contract version.</param>
/// <param name="IndexVersion">Quest index version used to derive this snapshot.</param>
/// <param name="StatusVersion">Derived status snapshot version.</param>
/// <param name="GeneratedAtUtc">UTC timestamp when this snapshot was generated.</param>
/// <param name="Stats">Aggregate quest/objective counters.</param>
/// <param name="Profile">Selected profile information.</param>
/// <param name="Traders">Trader progression information for the profile.</param>
/// <param name="Quests">Per-quest status and objective state payload.</param>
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
/// <param name="QuestCount">Total number of quests in the snapshot.</param>
/// <param name="ObjectiveCount">Total number of tracked objectives.</param>
/// <param name="CompleteObjectiveCount">Number of complete objectives.</param>
/// <param name="InProgressObjectiveCount">Number of in-progress objectives.</param>
/// <param name="UnknownObjectiveCount">Number of objectives with unknown progress.</param>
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
/// <param name="ProfileId">Profile id.</param>
/// <param name="Nickname">Profile nickname.</param>
/// <param name="Side">Profile side.</param>
/// <param name="Level">Profile level.</param>
public sealed record QuestStatusProfileDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level
);

/// <summary>
/// Trader progression details for the selected profile.
/// </summary>
/// <param name="TraderId">Trader id.</param>
/// <param name="LoyaltyLevel">Current loyalty level.</param>
/// <param name="SalesSum">Current sales total.</param>
/// <param name="Standing">Current trader standing value.</param>
/// <param name="NextResupply">Unix timestamp for next trader resupply.</param>
/// <param name="Unlocked">Whether the trader is unlocked.</param>
/// <param name="Disabled">Whether the trader is disabled.</param>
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
/// Per-quest status data including objective progress markers.
/// </summary>
/// <param name="QuestId">Quest id.</param>
/// <param name="Status">Quest status enum value.</param>
/// <param name="CompletedConditionIds">Completed condition ids for this quest.</param>
/// <param name="Objectives">Derived objective states for this quest.</param>
public sealed record QuestStatusQuestDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("status")] QuestStatus Status,
    [property: JsonPropertyName("completedConditionIds")] IReadOnlyList<string> CompletedConditionIds,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestStatusObjectiveDto> Objectives
);

/// <summary>
/// Objective-level status entry in status responses.
/// </summary>
/// <param name="ObjectiveId">Stable objective id.</param>
/// <param name="ConditionId">Source condition id.</param>
/// <param name="State">Derived objective progress state.</param>
/// <param name="Progress">Optional progress payload for counter-based objectives.</param>
/// <param name="Quantity">Optional quantity payload used by the tracker UI (current/required display).</param>
public sealed record QuestStatusObjectiveDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("state")] ObjectiveProgressState State,
    [property: JsonPropertyName("progress")] QuestStatusObjectiveProgressDto? Progress,
    [property: JsonPropertyName("quantity")] QuestStatusObjectiveQuantityDto? Quantity
);

/// <summary>
/// Numeric progress payload for an objective.
/// </summary>
/// <param name="Current">Current observed progress value.</param>
/// <param name="Required">Required value to complete the objective.</param>
/// <param name="Percent">Precomputed percentage in range 0-100.</param>
public sealed record QuestStatusObjectiveProgressDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required,
    [property: JsonPropertyName("percent")] int Percent
);


/// <summary>
/// Quantity payload rendered by the quest tracker UI.
/// </summary>
/// <param name="Current">Current observed objective value.</param>
/// <param name="Required">Required objective value.</param>
public sealed record QuestStatusObjectiveQuantityDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required
);
