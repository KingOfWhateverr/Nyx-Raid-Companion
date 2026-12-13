using System.Collections.Generic;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed record TaskIndexBuildContext(string ApiVersion, int MaxValidTaskLevel);

internal sealed record TaskIndexBuildResult(
    TaskIndexResponseDto Dto,
    Dictionary<string, int> UnknownConditionTypes,
    bool Success,
    string ContentHash);

internal sealed record TaskDefinitionBuildModel(
    SptQuest Task,
    string TaskId,
    string InternalTaskName,
    string NameLocaleKey,
    string DisplayTaskName,
    string? TraderId,
    string? DbLocation,
    string RequiredSide,
    int? MinLevel,
    IReadOnlyList<SptQuestCondition> StartConditions,
    IReadOnlyList<object?> FinishConditions,
    IReadOnlyList<object?> FailConditions);

internal sealed record TaskPreparedDefinitionBuildModel(
    TaskDefinitionBuildModel Definition,
    IReadOnlyList<string> EventPrerequisiteTaskIds,
    IReadOnlyList<JsonElement>? SerializedStartConditions = null);

internal sealed record TaskObjectiveBuildModel(
    IReadOnlyList<TaskIndexObjectiveDto> Objectives,
    IReadOnlyList<TaskIndexObjectiveDto> FailObjectives,
    IReadOnlyList<TaskFailRuleDto> FailRules,
    int RootCount,
    int LeafCount,
    TaskDisplayLocationDto DisplayLocation);

internal sealed record TaskPrerequisiteBuildModel(
    IReadOnlyList<TaskStartRequirementDto> StartRequirements,
    IReadOnlyList<TaskLinkDto> Links,
    int? AcceptDelaySecondsMin,
    int? AcceptDelaySecondsMax);

internal sealed record TaskRewardBuildModel(
    IReadOnlyList<TaskRewardDto> StartingItems,
    IReadOnlyList<TaskRewardDto> Rewards,
    IReadOnlyList<TaskRewardDto> FailRewards);
