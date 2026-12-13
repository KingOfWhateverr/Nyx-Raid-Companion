using System.Collections.Generic;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestCondition = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed record QuestIndexBuildContext(string ApiVersion, int MaxValidQuestLevel);

internal sealed record QuestIndexBuildResult(
    QuestIndexResponseDto Dto,
    Dictionary<string, int> UnknownConditionTypes,
    bool Success,
    string ContentHash);

internal sealed record QuestDefinitionBuildModel(
    SptQuest Quest,
    string QuestId,
    string InternalQuestName,
    string NameLocaleKey,
    string DisplayQuestName,
    string? TraderId,
    string? DbLocation,
    string RequiredSide,
    int? MinLevel,
    IReadOnlyList<SptQuestCondition> StartConditions,
    IReadOnlyList<object?> FinishConditions,
    IReadOnlyList<object?> FailConditions);

internal sealed record QuestPreparedDefinitionBuildModel(
    QuestDefinitionBuildModel Definition,
    IReadOnlyList<string> EventPrerequisiteQuestIds,
    IReadOnlyList<JsonElement>? SerializedStartConditions = null);

internal sealed record QuestObjectiveBuildModel(
    IReadOnlyList<QuestIndexObjectiveDto> Objectives,
    IReadOnlyList<QuestIndexObjectiveDto> FailObjectives,
    IReadOnlyList<QuestFailRuleDto> FailRules,
    int RootCount,
    int LeafCount,
    QuestDisplayLocationDto DisplayLocation);

internal sealed record QuestPrerequisiteBuildModel(
    IReadOnlyList<QuestStartRequirementDto> StartRequirements,
    IReadOnlyList<QuestLinkDto> Links,
    int? AcceptDelaySecondsMin,
    int? AcceptDelaySecondsMax);

internal sealed record QuestRewardBuildModel(
    IReadOnlyList<QuestRewardDto> StartingItems,
    IReadOnlyList<QuestRewardDto> Rewards,
    IReadOnlyList<QuestRewardDto> FailRewards);
