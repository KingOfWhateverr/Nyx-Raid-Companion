using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskStatusResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("stats")] TaskStatusStatsDto Stats,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("traders")] IReadOnlyList<TaskStatusTraderInfoDto> Traders,
    [property: JsonPropertyName("tasks")] IReadOnlyList<TaskStatusTaskDto> Tasks,
    [property: JsonPropertyName("repeatableTasks"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RepeatableTaskDto>? RepeatableTasks = null
);

public sealed record TaskStatusVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile
);

public sealed record TaskStatusUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("statusVersion")] string StatusVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile
);

public sealed record TaskStatusStatsDto(
    [property: JsonPropertyName("taskCount")] int TaskCount,
    [property: JsonPropertyName("objectiveCount")] int ObjectiveCount,
    [property: JsonPropertyName("completeObjectiveCount")] int CompleteObjectiveCount,
    [property: JsonPropertyName("inProgressObjectiveCount")] int InProgressObjectiveCount,
    [property: JsonPropertyName("unknownObjectiveCount")] int UnknownObjectiveCount
);

public sealed record TaskStatusProfileDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("experience")] long Experience = 0,
    [property: JsonPropertyName("prestigeLevel")] int PrestigeLevel = 0,
    [property: JsonPropertyName("prestige")] ProfilePrestigeSummaryDto? Prestige = null,
    [property: JsonPropertyName("leagueRank"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LeagueRank = null,
    [property: JsonPropertyName("leagueMaxRank"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LeagueMaxRank = null,
    [property: JsonPropertyName("leagueRankName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LeagueRankName = null,
    [property: JsonPropertyName("unlockedLocations"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? UnlockedLocations = null
);

public sealed record TaskStatusTraderInfoDto(
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("salesSum")] double SalesSum,
    [property: JsonPropertyName("standing")] double Standing,
    [property: JsonPropertyName("nextResupply")] long NextResupply,
    [property: JsonPropertyName("unlocked")] bool Unlocked,
    [property: JsonPropertyName("disabled")] bool Disabled
);

public sealed record TaskStatusTaskDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("status")] TaskStatus Status,
    [property: JsonPropertyName("completedConditionIds")] IReadOnlyList<string> CompletedConditionIds,
    [property: JsonPropertyName("objectives")] IReadOnlyList<TaskStatusObjectiveDto> Objectives,
    [property: JsonPropertyName("availableAfterUnlockUnix"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? AvailableAfterUnlockUnix = null
);

public sealed record TaskStatusObjectiveDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("state")] ObjectiveProgressState State,
    [property: JsonPropertyName("progress")] TaskStatusObjectiveProgressDto? Progress,
    [property: JsonPropertyName("quantity")] TaskStatusObjectiveQuantityDto? Quantity
);

public sealed record TaskStatusObjectiveProgressDto(
    [property: JsonPropertyName("current")] double Current,
    [property: JsonPropertyName("required")] double Required,
    [property: JsonPropertyName("percent")] int Percent
);

public sealed record TaskStatusObjectiveQuantityDto(
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("required")] int Required
);

public sealed record RepeatableTaskDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] TaskStatus Status,
    [property: JsonPropertyName("endTimeUnix")] long? EndTimeUnix,
    [property: JsonPropertyName("xpReward")] int XpReward,
    [property: JsonPropertyName("rewards")] IReadOnlyList<TaskRewardDto> Rewards,
    [property: JsonPropertyName("objectives")] IReadOnlyList<RepeatableTaskObjectiveDto> Objectives
);

public sealed record RepeatableTaskObjectiveDto(
    [property: JsonPropertyName("objectiveId")] string ObjectiveId,
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("conditionType")] string? ConditionType,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("map")] MapRefDto? Map,
    [property: JsonPropertyName("requiredCount")] int RequiredCount,
    [property: JsonPropertyName("currentCount")] int CurrentCount,
    [property: JsonPropertyName("state")] ObjectiveProgressState State,
    [property: JsonPropertyName("requiredItems")] IReadOnlyList<TaskItemRequirementDto>? RequiredItems = null,
    [property: JsonPropertyName("raidConstraints")] TaskRaidConstraintsDto? RaidConstraints = null
);
