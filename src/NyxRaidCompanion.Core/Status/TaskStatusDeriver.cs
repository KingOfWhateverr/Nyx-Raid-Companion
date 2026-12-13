using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Status;

public sealed class TaskStatusDeriver
{
    public static TaskStatusResponseDto Derive(
        TaskStatusProjection projection,
        string apiVersion,
        string statusVersion,
        DateTimeOffset generatedAtUtc,
        string profileId,
        string profileNickname,
        string profileSide,
        int profileLevel,
        IReadOnlyList<TaskStatusTraderInfoDto> traderInfos,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedConditionIdsByTaskId,
        IReadOnlyDictionary<string, int> taskConditionCounterByConditionId,
        long profileExperience = 0,
        IReadOnlyDictionary<string, long>? availableAfterUnlockUnixByTaskId = null,
        IReadOnlyList<RepeatableTaskDto>? repeatableTasks = null,
        Func<string, string, TaskLiveProgress?>? resolveLiveProgress = null)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(apiVersion);
        ArgumentNullException.ThrowIfNull(statusVersion);
        ArgumentNullException.ThrowIfNull(profileId);
        ArgumentNullException.ThrowIfNull(profileNickname);
        ArgumentNullException.ThrowIfNull(profileSide);
        ArgumentNullException.ThrowIfNull(traderInfos);
        ArgumentNullException.ThrowIfNull(taskStatusById);
        ArgumentNullException.ThrowIfNull(completedConditionIdsByTaskId);
        ArgumentNullException.ThrowIfNull(taskConditionCounterByConditionId);

        var tasks = new List<TaskStatusTaskDto>(projection.TaskCount);

        var totalObjectives = 0;
        var completeObjectives = 0;
        var inProgressObjectives = 0;
        var unknownObjectives = 0;

        foreach (var task in projection.Tasks)
        {
            var taskId = task.TaskId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(taskId))
            {
                continue;
            }

            var status = taskStatusById.TryGetValue(taskId, out var s) ? s : TaskStatus.Locked;

            var completed = completedConditionIdsByTaskId.TryGetValue(taskId, out var cc)
                ? cc.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            var completedSet = completed.Count == 0
                ? null
                : new HashSet<string>(completed, StringComparer.OrdinalIgnoreCase);

            var tmpObjectives = new List<TempObjective>(task.Objectives.Count);

            foreach (var obj in task.Objectives)
            {
                totalObjectives++;

                var objectiveId = obj.ObjectiveId ?? string.Empty;
                var conditionId = obj.ConditionId ?? string.Empty;

                var state = DeriveObjectiveState(status, conditionId, completedSet);

                TaskStatusObjectiveProgressDto? progress = null;
                TaskStatusObjectiveQuantityDto? quantity = null;

                var hasCounter = taskConditionCounterByConditionId.TryGetValue(conditionId, out var counter);
                var liveProgress = resolveLiveProgress?.Invoke(taskId, conditionId);
                var required = !hasCounter || obj.RequiredCount <= 0
                    ? liveProgress?.Target ?? obj.RequiredCount
                    : obj.RequiredCount;
                if (required > 0)
                {
                    var current = hasCounter ? counter : liveProgress?.Current ?? 0d;
                    var meetsRequirement = hasCounter ? current >= required : liveProgress?.IsComplete == true;
                    if (state != ObjectiveProgressState.Unknown && meetsRequirement)
                    {
                        state = ObjectiveProgressState.Complete;
                    }

                    current = state == ObjectiveProgressState.Complete ? required : Math.Clamp(current, 0d, required);
                    var maximumPercent = !hasCounter && liveProgress is { IsComplete: false }
                        && state != ObjectiveProgressState.Complete ? 99 : 100;
                    var percent = Math.Clamp((int)Math.Floor(current / required * 100d + 1e-9), 0, maximumPercent);
                    progress = new TaskStatusObjectiveProgressDto(current, required, percent);
                    if (liveProgress is null)
                    {
                        quantity = new TaskStatusObjectiveQuantityDto((int)current, obj.RequiredCount);
                    }
                }

                tmpObjectives.Add(new TempObjective(
                    ObjectiveId: objectiveId,
                    ConditionId: conditionId,
                    TaskType: obj.TaskType,
                    State: state,
                    Progress: progress,
                    Quantity: quantity));
            }

            ApplyFindItemStateOverrides(tmpObjectives);

            var objectiveDtos = new List<TaskStatusObjectiveDto>(tmpObjectives.Count);
            foreach (var t in tmpObjectives)
            {
                switch (t.State)
                {
                    case ObjectiveProgressState.Complete:
                        completeObjectives++;
                        break;
                    case ObjectiveProgressState.InProgress:
                        inProgressObjectives++;
                        break;
                    default:
                        unknownObjectives++;
                        break;
                }

                objectiveDtos.Add(new TaskStatusObjectiveDto(
                    ObjectiveId: t.ObjectiveId,
                    ConditionId: t.ConditionId,
                    State: t.State,
                    Progress: t.Progress,
                    Quantity: t.Quantity));
            }

            long? availableAfterUnlockUnix = null;
            if (status == TaskStatus.AvailableAfter
                && availableAfterUnlockUnixByTaskId is not null
                && availableAfterUnlockUnixByTaskId.TryGetValue(taskId, out var unlockUnix)
                && unlockUnix > 0)
            {
                availableAfterUnlockUnix = unlockUnix;
            }

            tasks.Add(new TaskStatusTaskDto(
                TaskId: taskId,
                Status: status,
                CompletedConditionIds: completed,
                Objectives: objectiveDtos,
                AvailableAfterUnlockUnix: availableAfterUnlockUnix));
        }

        var stats = new TaskStatusStatsDto(
            TaskCount: tasks.Count,
            ObjectiveCount: totalObjectives,
            CompleteObjectiveCount: completeObjectives,
            InProgressObjectiveCount: inProgressObjectives,
            UnknownObjectiveCount: unknownObjectives);

        return new TaskStatusResponseDto(
            ApiVersion: apiVersion,
            IndexVersion: projection.IndexVersion,
            StatusVersion: statusVersion,
            GeneratedAtUtc: generatedAtUtc.UtcDateTime.ToString("O"),
            Stats: stats,
            Profile: new TaskStatusProfileDto(
                ProfileId: profileId,
                Nickname: profileNickname,
                Side: profileSide,
                Level: profileLevel,
                Experience: profileExperience),
            Traders: traderInfos,
            Tasks: tasks,
            RepeatableTasks: repeatableTasks);
    }

    private static ObjectiveProgressState DeriveObjectiveState(
        TaskStatus taskStatus,
        string conditionId,
        HashSet<string>? completedConditionIds)
    {
        if (taskStatus is TaskStatus.Success or TaskStatus.AvailableForFinish)
        {
            return ObjectiveProgressState.Complete;
        }

        if (!string.IsNullOrWhiteSpace(conditionId) && completedConditionIds is not null && completedConditionIds.Contains(conditionId))
        {
            return ObjectiveProgressState.Complete;
        }

        if (taskStatus == TaskStatus.Started)
        {
            return ObjectiveProgressState.InProgress;
        }

        return ObjectiveProgressState.Unknown;
    }

    private static bool IsHandInObjective(string? taskType)
    {
        if (string.IsNullOrWhiteSpace(taskType))
        {
            return false;
        }

        return taskType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
               || taskType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
               || taskType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFindObjective(string? taskType)
    {
        if (string.IsNullOrWhiteSpace(taskType))
        {
            return false;
        }

        return taskType.Equals("FindItem", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyFindItemStateOverrides(List<TempObjective> objectives)
    {
        if (objectives.Count == 0)
        {
            return;
        }

        var byObjectiveId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < objectives.Count; i++)
        {
            var id = objectives[i].ObjectiveId;
            if (!string.IsNullOrWhiteSpace(id) && !byObjectiveId.TryGetValue(id, out _))
            {
                byObjectiveId.Add(id, i);
            }
        }

        var pairedFindIndexes = new HashSet<int>();

        for (var handIndex = 0; handIndex < objectives.Count; handIndex++)
        {
            var hand = objectives[handIndex];
            if (!IsHandInObjective(hand.TaskType))
            {
                continue;
            }

            int? findIndex = null;

            var handId = hand.ObjectiveId;
            if (!string.IsNullOrWhiteSpace(handId))
            {
                var dot = handId.LastIndexOf('.');
                if (dot > 0)
                {
                    var parentId = handId.Substring(0, dot);
                    if (byObjectiveId.TryGetValue(parentId, out var parentIndex))
                    {
                        if (IsFindObjective(objectives[parentIndex].TaskType))
                        {
                            findIndex = parentIndex;
                        }
                    }
                }
            }

            if (findIndex is null)
            {
                for (var j = handIndex - 1; j >= 0; j--)
                {
                    if (!IsFindObjective(objectives[j].TaskType))
                    {
                        continue;
                    }

                    if (pairedFindIndexes.Contains(j))
                    {
                        continue;
                    }

                    findIndex = j;
                    break;
                }
            }

            if (findIndex is null)
            {
                continue;
            }

            var fi = findIndex.Value;
            pairedFindIndexes.Add(fi);

            var find = objectives[fi];
            objectives[fi] = find with
            {
                State = hand.State,
                Progress = null
            };
        }
    }

    private sealed record TempObjective(
        string ObjectiveId,
        string ConditionId,
        string? TaskType,
        ObjectiveProgressState State,
        TaskStatusObjectiveProgressDto? Progress,
        TaskStatusObjectiveQuantityDto? Quantity);
}

public readonly record struct TaskLiveProgress(double Current, double Target, bool IsComplete)
{
    public static TaskLiveProgress Evaluate(double current, double target, string? compareMethod)
    {
        if (!double.IsFinite(current))
        {
            return new TaskLiveProgress(0d, target > 0 ? target : 1d, false);
        }

        var complete = compareMethod?.Trim() switch
        {
            ">" => current > target,
            "<" => current < target,
            "<=" => current <= target,
            "=" or "==" => current == target,
            "!=" => current != target,
            _ => current >= target,
        };

        if (target <= 0 || compareMethod?.Trim() is "<" or "<=" or "!=")
        {
            return new TaskLiveProgress(complete ? 1d : 0d, 1d, complete);
        }

        return new TaskLiveProgress(complete ? target : Math.Clamp(current, 0d, target), target, complete);
    }
}
