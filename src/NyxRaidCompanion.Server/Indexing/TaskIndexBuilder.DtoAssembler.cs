using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskIndexDtoAssembler
{
    public TaskIndexTaskDto AssembleTask(
        TaskDefinitionBuildModel definition,
        TaskObjectiveBuildModel objectiveBuild,
        TaskPrerequisiteBuildModel prerequisiteBuild,
        TaskRewardBuildModel rewardBuild,
        string? traderName,
        TaskEventMetadataDto? eventMetadata)
    {
        return new TaskIndexTaskDto(
            TaskId: definition.TaskId,
            TaskType: definition.Task.Type.ToString(),
            TaskName: definition.InternalTaskName,
            NameLocaleKey: definition.NameLocaleKey,
            Name: definition.DisplayTaskName,
            TraderId: definition.TraderId,
            TraderName: traderName,
            DbLocation: definition.DbLocation,
            DisplayLocation: objectiveBuild.DisplayLocation,
            MinLevel: definition.MinLevel,
            StartRequirements: prerequisiteBuild.StartRequirements,
            RequiredSide: definition.RequiredSide,
            AcceptDelaySecondsMin: prerequisiteBuild.AcceptDelaySecondsMin,
            AcceptDelaySecondsMax: prerequisiteBuild.AcceptDelaySecondsMax,
            StartingItems: rewardBuild.StartingItems,
            Rewards: rewardBuild.Rewards,
            FailRewards: rewardBuild.FailRewards,
            Links: prerequisiteBuild.Links,
            ObjectiveRootCount: objectiveBuild.RootCount,
            ObjectiveLeafCount: objectiveBuild.LeafCount,
            Status: 0,
            Objectives: objectiveBuild.Objectives,
            FailObjectives: objectiveBuild.FailObjectives,
            FailRules: objectiveBuild.FailRules,
            Event: eventMetadata,
            IsModded: TaskSourceClassifier.Classify(definition.TaskId, definition.TraderId).IsModded);
    }

    public List<TaskIndexTaskDto> FinalizeTaskOrdering(List<TaskIndexTaskDto> tasks)
    {
        return tasks
            .OrderBy(q => q.TraderId is null)
            .ThenBy(q => q.TraderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(q => q.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public TaskIndexResponseDto AssembleResponse(
        string apiVersion,
        IReadOnlyList<TaskIndexTaskDto> tasks,
        int totalObjectiveRoots,
        int totalObjectiveLeaves,
        MapResolutionCounters mapResolutionCounters,
        long buildDurationMs,
        string? localeCode = null,
        string? taskKeyCatalogHash = null,
        string? mapOverrideCatalogHash = null)
    {
        var stats = new TaskIndexStatsDto(
            TaskCount: tasks.Count,
            ObjectiveRootCount: totalObjectiveRoots,
            ObjectiveLeafCount: totalObjectiveLeaves,
            MapResolvedLeafCount: mapResolutionCounters.Resolved,
            MapUnresolvedLeafCount: mapResolutionCounters.Unresolved,
            MapResolvedByLocationIdCount: mapResolutionCounters.ResolvedByLocationId,
            MapResolvedByZoneIdCount: mapResolutionCounters.ResolvedByZoneId,
            MapResolvedByAliasCount: mapResolutionCounters.ResolvedByAlias,
            MapResolvedByTargetCount: mapResolutionCounters.ResolvedByTarget);

        var indexVersion = TaskIndexBuilder.ComputeContentHash(
            apiVersion,
            stats,
            tasks,
            localeCode,
            taskKeyCatalogHash,
            mapOverrideCatalogHash);
        return new TaskIndexResponseDto(
            ApiVersion: apiVersion,
            IndexVersion: indexVersion,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            BuildDurationMs: buildDurationMs,
            Stats: stats,
            Tasks: tasks);
    }
}
