using System.Collections.Generic;

namespace NyxRaidCompanion.Core.Status;

public sealed record TaskStatusProjection(
    string IndexVersion,
    IReadOnlyList<TaskStatusProjectionTask> Tasks,
    int TaskCount,
    int ObjectiveCount);

public sealed record TaskStatusProjectionTask(
    string TaskId,
    IReadOnlyList<TaskStatusProjectionObjective> Objectives);

public sealed record TaskStatusProjectionObjective(
    string ObjectiveId,
    string ConditionId,
    string? TaskType,
    int RequiredCount,
    IReadOnlyList<string>? TargetItemTpls = null,
    string? ParentConditionId = null,
    IReadOnlyList<string>? VisibilityConditionTargets = null);
