using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class TaskStatusVersionCache
{
    private const int MaxCachedVersions = 16;

    private readonly object _gate = new();
    private readonly Dictionary<string, PreparedTaskStatusState> _statesByVersion = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _lruOrder = new(MaxCachedVersions);

    internal TaskStatusVersionKeys GetOrCreateVersionKeys(TaskTreeIndexResponseDto tree)
        => GetOrCreateState(tree).VersionKeys;

    public TaskStatusProjection GetOrCreateProjection(TaskTreeIndexResponseDto tree)
        => GetOrCreateState(tree).Projection;

    private PreparedTaskStatusState GetOrCreateState(TaskTreeIndexResponseDto tree)
    {
        var indexVersion = tree.IndexVersion ?? string.Empty;

        lock (_gate)
        {
            if (_statesByVersion.TryGetValue(indexVersion, out var cached))
            {
                TouchLruUnsafe(indexVersion);
                return cached;
            }

            var built = BuildState(tree);
            _statesByVersion[indexVersion] = built;
            TouchLruUnsafe(indexVersion);
            while (_lruOrder.Count > MaxCachedVersions)
            {
                var oldest = _lruOrder[0];
                _lruOrder.RemoveAt(0);
                _statesByVersion.Remove(oldest);
            }

            return built;
        }
    }

    private void TouchLruUnsafe(string indexVersion)
    {
        for (var i = 0; i < _lruOrder.Count; i++)
        {
            if (string.Equals(_lruOrder[i], indexVersion, StringComparison.OrdinalIgnoreCase))
            {
                _lruOrder.RemoveAt(i);
                break;
            }
        }

        _lruOrder.Add(indexVersion);
    }

    private static PreparedTaskStatusState BuildState(TaskTreeIndexResponseDto tree)
    {
        var taskLookup = new Dictionary<string, TaskBranchDto>(StringComparer.OrdinalIgnoreCase);
        var versionTaskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var versionConditionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projectionTasks = new List<TaskStatusProjectionTask>();
        var objectiveCount = 0;

        foreach (var trader in tree.Traders ?? Array.Empty<TaskTreeTraderDto>())
        {
            foreach (var task in trader.Tasks ?? Array.Empty<TaskBranchDto>())
            {
                var taskId = task.TaskId ?? string.Empty;
                if (string.IsNullOrWhiteSpace(taskId))
                {
                    continue;
                }

                var conditionIds = new List<string>();
                var objectives = new List<TaskStatusProjectionObjective>();
                AppendObjectiveProjection(task.Objectives, objectives, conditionIds);
                objectiveCount += objectives.Count;

                var taskConditionIds = new HashSet<string>(conditionIds, StringComparer.OrdinalIgnoreCase);
                versionTaskIds.Add(taskId);
                taskLookup.TryAdd(taskId, task);
                versionConditionIds.UnionWith(taskConditionIds);
                projectionTasks.Add(new TaskStatusProjectionTask(taskId, objectives.ToArray()));
            }
        }

        return new PreparedTaskStatusState(
            new TaskStatusProjection(
                IndexVersion: tree.IndexVersion ?? string.Empty,
                Tasks: projectionTasks.ToArray(),
                TaskCount: projectionTasks.Count,
                ObjectiveCount: objectiveCount),
            new TaskStatusVersionKeys(versionTaskIds, versionConditionIds)
            {
                TaskLookup = taskLookup.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            });
    }

    private static void AppendObjectiveProjection(
        IReadOnlyList<TaskConditionNodeDto>? roots,
        List<TaskStatusProjectionObjective> objectives,
        List<string> conditionIds)
    {
        if (roots is null || roots.Count == 0)
        {
            return;
        }

        var stack = new Stack<(TaskConditionNodeDto Node, string? ParentConditionId)>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push((roots[i], null));
        }

        while (stack.Count > 0)
        {
            var (node, parentConditionIdFromTree) = stack.Pop();
            var conditionId = node.ConditionId ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(conditionId))
            {
                conditionIds.Add(conditionId);
            }

            var parentConditionId = !string.IsNullOrWhiteSpace(node.ParentId)
                ? node.ParentId.Trim()
                : parentConditionIdFromTree;

            objectives.Add(new TaskStatusProjectionObjective(
                ObjectiveId: node.ObjectiveId ?? string.Empty,
                ConditionId: conditionId,
                TaskType: node.TaskType,
                RequiredCount: ResolveRequiredCount(node),
                TargetItemTpls: ResolveTargetItemTpls(node.RequiredItems),
                ParentConditionId: parentConditionId,
                VisibilityConditionTargets: ResolveVisibilityConditionTargets(node.VisibilityConditionTargets)));

            if (node.Children is null || node.Children.Count == 0)
            {
                continue;
            }

            var childParentConditionId = string.IsNullOrWhiteSpace(conditionId)
                ? parentConditionId
                : conditionId;
            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push((node.Children[i], childParentConditionId));
            }
        }
    }

    private static IReadOnlyList<string>? ResolveTargetItemTpls(IReadOnlyList<TaskItemRequirementDto>? requiredItems)
    {
        if (requiredItems is null || requiredItems.Count == 0)
        {
            return null;
        }

        List<string>? tpls = null;
        HashSet<string>? seen = null;
        for (var i = 0; i < requiredItems.Count; i++)
        {
            var req = requiredItems[i];
            if (req?.TargetItemTpls is null || req.TargetItemTpls.Count == 0)
            {
                continue;
            }

            for (var j = 0; j < req.TargetItemTpls.Count; j++)
            {
                var tpl = req.TargetItemTpls[j]?.Trim();
                if (string.IsNullOrWhiteSpace(tpl))
                {
                    continue;
                }

                seen ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (seen.Add(tpl))
                {
                    tpls ??= new List<string>(req.TargetItemTpls.Count);
                    tpls.Add(tpl);
                }
            }
        }

        return tpls is { Count: > 0 } ? tpls.ToArray() : null;
    }

    private static IReadOnlyList<string>? ResolveVisibilityConditionTargets(IReadOnlyList<string>? targets)
    {
        if (targets is null || targets.Count == 0)
        {
            return null;
        }

        List<string>? cleaned = null;
        for (var i = 0; i < targets.Count; i++)
        {
            var trimmed = targets[i]?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                cleaned ??= new List<string>(targets.Count);
                cleaned.Add(trimmed);
            }
        }

        return cleaned is { Count: > 0 } ? cleaned.ToArray() : null;
    }

    private static int ResolveRequiredCount(TaskConditionNodeDto objective)
    {
        if (objective.RequiredCount is > 0)
        {
            return objective.RequiredCount.Value;
        }

        if (objective.RequiredItems is null || objective.RequiredItems.Count == 0)
        {
            return 0;
        }

        var required = 0;
        foreach (var req in objective.RequiredItems)
        {
            if (req is null || req.Quantity <= 0)
            {
                continue;
            }

            required += req.Quantity;
        }

        return required;
    }

    private sealed record PreparedTaskStatusState(
        TaskStatusProjection Projection,
        TaskStatusVersionKeys VersionKeys)
    {
        public static PreparedTaskStatusState Empty { get; } = new(
            new TaskStatusProjection(string.Empty, Array.Empty<TaskStatusProjectionTask>(), 0, 0),
            TaskStatusVersionKeys.Empty);
    }
}

internal sealed record TaskStatusVersionKeys(
    IReadOnlySet<string> TaskIds,
    IReadOnlySet<string> ConditionIds)
{
    internal FrozenDictionary<string, TaskBranchDto> TaskLookup { get; init; } = FrozenDictionary<string, TaskBranchDto>.Empty;

    internal static TaskStatusVersionKeys Empty { get; } = new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase));
}
