using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record SquadMemberNeededItemDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("remainingCount")] int RemainingCount
);

public sealed record SquadMemberObjectiveDto(
    [property: JsonPropertyName("conditionId")] string ConditionId,
    [property: JsonPropertyName("objectiveText")] string ObjectiveText,
    [property: JsonPropertyName("mapIds")] IReadOnlyList<string> MapIds,
    [property: JsonPropertyName("currentProgress")] double CurrentProgress,
    [property: JsonPropertyName("requiredCount")] double RequiredCount,
    [property: JsonPropertyName("isComplete")] bool IsComplete
);

public sealed record SquadMemberTaskDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("status")] TaskStatus Status,
    [property: JsonPropertyName("mapIds")] IReadOnlyList<string> MapIds,
    [property: JsonPropertyName("remainingObjectives")] IReadOnlyList<SquadMemberObjectiveDto> RemainingObjectives,
    [property: JsonPropertyName("requiredKeyTpls")] IReadOnlyList<string> RequiredKeyTpls,
    [property: JsonPropertyName("neededFirItems")] IReadOnlyList<SquadMemberNeededItemDto> NeededFirItems,
    [property: JsonPropertyName("requiredKeys"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskKeyRequirementDto>? RequiredKeys = null
);

public sealed record SquadMemberProgressDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("fikaPresence"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FikaPresence,
    [property: JsonPropertyName("inRaidLocation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InRaidLocation,
    [property: JsonPropertyName("isDead"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsDead,
    [property: JsonPropertyName("isTransiting"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsTransiting,
    [property: JsonPropertyName("isSpectator"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsSpectator,
    [property: JsonPropertyName("activeTasks")] IReadOnlyList<SquadMemberTaskDto> ActiveTasks,
    [property: JsonPropertyName("ownedKeys")] IReadOnlyList<OwnedKeyStatusDto> OwnedKeys
);

public sealed record SquadProgressResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("squadVersion")] string SquadVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("members")] IReadOnlyList<SquadMemberProgressDto> Members
);
