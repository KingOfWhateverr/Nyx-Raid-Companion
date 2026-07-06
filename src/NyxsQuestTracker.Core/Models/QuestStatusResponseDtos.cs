using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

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

public sealed record QuestStatusVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile
);

public sealed record QuestStatusUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile
);

public sealed record QuestStatusStatsDto(
    [property: JsonPropertyName("questCount")] int QuestCount,
    [property: JsonPropertyName("objectiveCount")] int ObjectiveCount,
    [property: JsonPropertyName("completeObjectiveCount")] int CompleteObjectiveCount,
    [property: JsonPropertyName("inProgressObjectiveCount")] int InProgressObjectiveCount,
    [property: JsonPropertyName("unknownObjectiveCount")] int UnknownObjectiveCount
);

public sealed record QuestStatusProfileDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level
);

public sealed record QuestStatusTraderInfoDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("salesSum")] double SalesSum,
    [property: JsonPropertyName("standing")] double Standing,
    [property: JsonPropertyName("nextResupply")] long NextResupply,
    [property: JsonPropertyName("unlocked")] bool Unlocked,
    [property: JsonPropertyName("disabled")] bool Disabled
);

public sealed record QuestStatusQuestDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("status")] QuestStatus Status,
    [property: JsonPropertyName("completedConditionIds")] IReadOnlyList<string> CompletedConditionIds,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestStatusObjectiveDto> Objectives
);

public sealed record QuestStatusObjectiveDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("state")] ObjectiveProgressState State,
    [property: JsonPropertyName("progress")] QuestStatusObjectiveProgressDto? Progress,
    [property: JsonPropertyName("quantity")] QuestStatusObjectiveQuantityDto? Quantity
);

public sealed record QuestStatusObjectiveProgressDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required,
    [property: JsonPropertyName("percent")] int Percent
);

public sealed record QuestStatusObjectiveQuantityDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required
);
