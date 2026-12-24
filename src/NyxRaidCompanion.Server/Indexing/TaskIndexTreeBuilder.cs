using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.DI.Annotations;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class TaskIndexTreeBuilder
{
    private const int CyclicDepthSentinel = 9999;
    private const string CurrentTreeApiVersion = RaidBoardVersions.ApiVersion;

    private readonly Story.StoryIndexProvider? _story;
    private readonly TaskIndexRewardExtractor _rewardExtractor;
    private readonly TraderTaskAssortUnlockIndex _taskAssortUnlockIndex;
    private readonly TraderTaskServiceUnlockIndex _taskServiceUnlockIndex;
    private readonly HideoutTaskProductionUnlockIndex _taskProductionUnlockIndex;
    private readonly TaskKeyCatalog? _taskKeyCatalog;
    private readonly SptDisplayNameResolver? _displayNameResolver;

    public TaskIndexTreeBuilder(
        TaskIndexRewardExtractor rewardExtractor,
        TraderTaskAssortUnlockIndex taskAssortUnlockIndex,
        TraderTaskServiceUnlockIndex taskServiceUnlockIndex,
        HideoutTaskProductionUnlockIndex taskProductionUnlockIndex,
        TaskKeyCatalog? taskKeyCatalog = null,
        SptDisplayNameResolver? displayNameResolver = null, Story.StoryIndexProvider? story = null)
    {
        _rewardExtractor = rewardExtractor;
        _taskAssortUnlockIndex = taskAssortUnlockIndex;
        _taskServiceUnlockIndex = taskServiceUnlockIndex;
        _taskProductionUnlockIndex = taskProductionUnlockIndex;
        _taskKeyCatalog = taskKeyCatalog;
        _displayNameResolver = displayNameResolver;
        _story = story;
    }

    public TaskTreeIndexResponseDto BuildTreeFromIndex(TaskIndexResponseDto index, long buildDurationMs)
    {
        _taskProductionUnlockIndex.Refresh();
        var tasks = index.Tasks;
        var impacts = _story?.GetSideTaskImpactsByTaskId();

        var taskTraderById = tasks
            .Where(q => !string.IsNullOrWhiteSpace(q.TaskId))
            .DistinctBy(q => q.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(q => q.TaskId, q => q.TraderId, StringComparer.OrdinalIgnoreCase);

        var prereqEdgesBySource = new Dictionary<string, List<TaskLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var prereqEdgesByTarget = new Dictionary<string, List<TaskLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesBySource = new Dictionary<string, List<TaskLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesByTarget = new Dictionary<string, List<TaskLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);

        void AddEdge(
            Dictionary<string, List<TaskLinkDtoV2>> bySource,
            Dictionary<string, List<TaskLinkDtoV2>> byTarget,
            string sourceId,
            string targetId,
            string trigger,
            IReadOnlyList<int>? statuses,
            int? availableAfterSeconds = null,
            int? availableAfterSecondsMax = null)
        {
            var targetTrader = taskTraderById.TryGetValue(targetId, out var t) ? t : null;
            var edge = new TaskLinkDtoV2(
                trigger,
                sourceId,
                targetId,
                targetTrader,
                statuses,
                availableAfterSeconds,
                availableAfterSecondsMax);

            if (!bySource.TryGetValue(sourceId, out var sList))
            {
                sList = new List<TaskLinkDtoV2>();
                bySource[sourceId] = sList;
            }
            sList.Add(edge);

            if (!byTarget.TryGetValue(targetId, out var tList))
            {
                tList = new List<TaskLinkDtoV2>();
                byTarget[targetId] = tList;
            }
            tList.Add(edge);
        }

        foreach (var q in tasks)
        {
            if (string.IsNullOrWhiteSpace(q.TaskId) || !taskTraderById.ContainsKey(q.TaskId))
            {
                continue;
            }

            foreach (var link in q.Links)
            {
                if (string.IsNullOrWhiteSpace(link.TargetTaskId) || !taskTraderById.ContainsKey(link.TargetTaskId))
                {
                    continue;
                }

                if (string.Equals(link.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                {
                    var (availableAfterSeconds, availableAfterSecondsMax) = ResolveAvailableAfterSecondsRange(
                        q.StartRequirements,
                        link.TargetTaskId);
                    AddEdge(
                        prereqEdgesBySource,
                        prereqEdgesByTarget,
                        link.TargetTaskId,
                        q.TaskId,
                        InferTrigger(link.TargetStatuses),
                        link.TargetStatuses,
                        availableAfterSeconds,
                        availableAfterSecondsMax);
                }
                else if (string.Equals(link.Kind, "FailsWhenTargetStatus", StringComparison.OrdinalIgnoreCase))
                {
                    AddEdge(
                        failEdgesBySource,
                        failEdgesByTarget,
                        link.TargetTaskId,
                        q.TaskId,
                        InferTrigger(link.TargetStatuses),
                        link.TargetStatuses);
                }
            }
        }

        static IReadOnlyList<TaskLinkDtoV2> GetEdges(Dictionary<string, List<TaskLinkDtoV2>> dict, string taskId)
            => dict.TryGetValue(taskId, out var list) ? list : Array.Empty<TaskLinkDtoV2>();

        var prereqIdsByTaskId = tasks
            .Where(q => !string.IsNullOrWhiteSpace(q.TaskId))
            .DistinctBy(q => q.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                q => q.TaskId,
                q => q.Links
                    .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.TargetTaskId)
                    .Where(id => !string.IsNullOrWhiteSpace(id) && taskTraderById.ContainsKey(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var depthByTaskId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int ComputeDepth(string taskId)
        {
            if (depthByTaskId.TryGetValue(taskId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(taskId))
            {
                return depthByTaskId[taskId] = CyclicDepthSentinel;
            }

            var prereqs = prereqIdsByTaskId.TryGetValue(taskId, out var list) ? list : null;
            var depth = 0;
            if (prereqs is not null && prereqs.Count > 0)
            {
                depth = 1 + prereqs.Select(ComputeDepth).DefaultIfEmpty(0).Max();
            }

            visiting.Remove(taskId);
            depthByTaskId[taskId] = depth;
            return depth;
        }

        foreach (var q in tasks)
        {
            if (!string.IsNullOrWhiteSpace(q.TaskId))
            {
                ComputeDepth(q.TaskId);
            }
        }

        var traders = tasks
            .GroupBy(q => q.TraderId ?? "<missing-trader>", StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var traderId = g.Key;
                var traderName = g.Select(x => x.TraderName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                var traderTasks = g.ToList();
                var traderTaskById = traderTasks
                    .Where(q => !string.IsNullOrWhiteSpace(q.TaskId))
                    .ToDictionary(q => q.TaskId, q => q, StringComparer.OrdinalIgnoreCase);

                // Kahn’s sort emits ready tasks in priority order. Append cyclic leftovers deterministically.
                var indegree = traderTasks.ToDictionary(q => q.TaskId, _ => 0, StringComparer.OrdinalIgnoreCase);
                var outgoing = traderTasks.ToDictionary(q => q.TaskId, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

                foreach (var q in traderTasks)
                {
                    var prereqsAll = prereqIdsByTaskId.TryGetValue(q.TaskId, out var list) ? list : null;
                    if (prereqsAll is null || prereqsAll.Count == 0)
                    {
                        continue;
                    }

                    foreach (var prereqId in prereqsAll)
                    {
                        if (!traderTaskById.ContainsKey(prereqId))
                        {
                            continue;
                        }

                        outgoing[prereqId].Add(q.TaskId);
                        indegree[q.TaskId] = indegree[q.TaskId] + 1;
                    }
                }

                int GlobalDepth(TaskIndexTaskDto q) => depthByTaskId.TryGetValue(q.TaskId, out var d) ? d : CyclicDepthSentinel;

                int CompareReady(TaskIndexTaskDto a, TaskIndexTaskDto b)
                {
                    var cmp = (a.MinLevel ?? 0).CompareTo(b.MinLevel ?? 0);
                    if (cmp != 0) return cmp;

                    cmp = GlobalDepth(a).CompareTo(GlobalDepth(b));
                    if (cmp != 0) return cmp;

                    cmp = RequiredSideSortKey(a.RequiredSide).CompareTo(RequiredSideSortKey(b.RequiredSide));
                    if (cmp != 0) return cmp;

                    cmp = string.Compare(a.Name ?? a.TaskId, b.Name ?? b.TaskId, StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;

                    return string.Compare(a.TaskId, b.TaskId, StringComparison.OrdinalIgnoreCase);
                }

                var ready = new SortedSet<TaskIndexTaskDto>(Comparer<TaskIndexTaskDto>.Create(CompareReady));
                foreach (var task in traderTasks)
                {
                    if (indegree.TryGetValue(task.TaskId, out var d) && d == 0)
                    {
                        ready.Add(task);
                    }
                }

                var orderedTasks = new List<TaskIndexTaskDto>(traderTasks.Count);
                var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (ready.Count > 0)
                {
                    var next = ready.Min!;
                    ready.Remove(next);

                    if (!emitted.Add(next.TaskId))
                    {
                        continue;
                    }

                    orderedTasks.Add(next);

                    foreach (var dst in outgoing[next.TaskId])
                    {
                        indegree[dst] = indegree[dst] - 1;
                        if (indegree[dst] == 0 && traderTaskById.TryGetValue(dst, out var dstReady) && !emitted.Contains(dstReady.TaskId))
                        {
                            ready.Add(dstReady);
                        }
                    }
                }

                if (orderedTasks.Count < traderTasks.Count)
                {
                    var remaining = traderTasks
                        .Where(q => !emitted.Contains(q.TaskId))
                        .ToList();
                    remaining.Sort(CompareReady);
                    orderedTasks.AddRange(remaining);
                }

                var branches = orderedTasks.Select(q =>
                {
                    var prereqs = q.Links
                        .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                        .Select(l => l.TargetTaskId)
                        .Where(id => !string.IsNullOrWhiteSpace(id) && taskTraderById.ContainsKey(id))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var mapFallback = q.DisplayLocation.Map;

                    static int CompareNode(TaskConditionNodeDto a, TaskConditionNodeDto b)
                    {
                        var ai = a.ConditionIndex ?? int.MaxValue;
                        var bi = b.ConditionIndex ?? int.MaxValue;
                        var c = ai.CompareTo(bi);
                        return c != 0 ? c : string.Compare(a.ConditionId, b.ConditionId, StringComparison.OrdinalIgnoreCase);
                    }

                    static void SortRecursive(List<TaskConditionNodeDto> nodes)
                    {
                        nodes.Sort(CompareNode);
                        foreach (var n in nodes)
                        {
                            if (n.Children.Count > 0)
                            {
                                SortRecursive(n.Children);
                            }
                        }
                    }

                    List<TaskConditionNodeDto> BuildRoots(IReadOnlyList<TaskIndexObjectiveDto> objectiveDtos)
                    {
                        var flatLeaves = objectiveDtos.SelectMany(o => o.Leaves.Select(l => (Leaf: l, RootConditionId: o.RootConditionId))).ToList();
                        var nodeByConditionId = new Dictionary<string, TaskConditionNodeDto>(StringComparer.OrdinalIgnoreCase);

                        foreach (var x in flatLeaves)
                        {
                            var key = x.Leaf.ConditionId;
                            if (string.IsNullOrWhiteSpace(key) || nodeByConditionId.ContainsKey(key))
                            {
                                continue;
                            }

                            var targetTaskId = string.Equals(x.Leaf.ConditionType, "Quest", StringComparison.OrdinalIgnoreCase)
                                && !string.IsNullOrWhiteSpace(x.Leaf.Target)
                                ? x.Leaf.Target.Trim()
                                : null;

                            nodeByConditionId[key] = new TaskConditionNodeDto(
                                ObjectiveId: x.Leaf.ObjectiveId,
                                ConditionId: x.Leaf.ConditionId,
                                RootConditionId: x.RootConditionId,
                                TaskId: q.TaskId,
                                Map: x.Leaf.Map ?? mapFallback,
                                TaskType: x.Leaf.ConditionType,
                                TargetTaskId: targetTaskId,
                                ConditionText: x.Leaf.ObjectiveText,
                                RequiredCount: x.Leaf.RequiredCount,
                                RequiredItems: x.Leaf.RequiredItems,
                                CompletionState: "Unknown",
                                ConditionIndex: x.Leaf.ConditionIndex,
                                ParentId: x.Leaf.ParentId,
                                VisibilityConditionTargets: x.Leaf.VisibilityConditionTargets ?? Array.Empty<string>(),
                                Children: new List<TaskConditionNodeDto>(),
                                WeaponAssembly: x.Leaf.WeaponAssembly,
                                RaidConstraints: x.Leaf.RaidConstraints,
                                ExitName: string.IsNullOrWhiteSpace(x.Leaf.ExitName) ? null : x.Leaf.ExitName.Trim(),
                                KillTargets: ResolveKillTargets(x.Leaf));
                        }

                        var roots = new List<TaskConditionNodeDto>();
                        foreach (var node in nodeByConditionId.Values)
                        {
                            var parentId = node.ParentId;
                            if (!string.IsNullOrWhiteSpace(parentId) && nodeByConditionId.TryGetValue(parentId, out var parent))
                            {
                                parent.Children.Add(node);
                            }
                            else
                            {
                                roots.Add(node);
                            }
                        }

                        SortRecursive(roots);
                        return roots;
                    }

                    var objectives = BuildRoots(q.Objectives);
                    var failConditions = BuildRoots(q.FailObjectives)
                        .Where(fc =>
                            string.IsNullOrWhiteSpace(fc.TargetTaskId)
                            || !string.Equals(fc.TaskType, "Quest", StringComparison.OrdinalIgnoreCase)
                            || taskTraderById.ContainsKey(fc.TargetTaskId))
                        .ToList();
                    var leadsTo = GetEdges(prereqEdgesBySource, q.TaskId);
                    var unlockedBy = GetEdges(prereqEdgesByTarget, q.TaskId);

                    var linked = new List<TaskLinkDtoV2>();
                    void AddLinked(IEnumerable<TaskLinkDtoV2> edges)
                    {
                        foreach (var e in edges)
                        {
                            var otherTaskId = string.Equals(e.SourceTaskId, q.TaskId, StringComparison.OrdinalIgnoreCase) ? e.TargetTaskId : e.SourceTaskId;
                            var otherTrader = taskTraderById.TryGetValue(otherTaskId, out var t) ? t : null;
                            if (!string.IsNullOrWhiteSpace(otherTrader) && !string.Equals(otherTrader, traderId, StringComparison.OrdinalIgnoreCase))
                            {
                                linked.Add(e);
                            }
                        }
                    }

                    AddLinked(GetEdges(failEdgesBySource, q.TaskId));
                    AddLinked(GetEdges(failEdgesByTarget, q.TaskId));
                    AddLinked(leadsTo);
                    AddLinked(unlockedBy);

                    linked = linked
                        .GroupBy(e => $"{e.Trigger}:{e.SourceTaskId}->{e.TargetTaskId}", StringComparer.OrdinalIgnoreCase)
                        .Select(x => x.First())
                        .ToList();

                    // TaskIndexBuilder already merges edition-filtered ProductionScheme unlocks; do not
                    // re-inject un-editioned production unlocks here when a task has zero remaining rewards.
                    var mergedRewards = q.Rewards.Count > 0
                        ? q.Rewards
                        : _rewardExtractor.MergeRewards(
                            q.Rewards,
                            _taskAssortUnlockIndex.GetRewardsForTask(q.TaskId),
                            _taskServiceUnlockIndex.GetRewardsForTask(q.TaskId));
                    var requiredKeys = _taskKeyCatalog?.GetRequirementsForTask(q.TaskId, _displayNameResolver);
                    if (requiredKeys is { Count: 0 })
                    {
                        requiredKeys = null;
                    }

                    var activeFailRules = q.FailRules
                        .Where(rule =>
                            string.IsNullOrWhiteSpace(rule.TargetTaskId)
                            || (!string.Equals(rule.Category, "TaskConsequence", StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(rule.Category, "QuestConsequence", StringComparison.OrdinalIgnoreCase))
                            || taskTraderById.ContainsKey(rule.TargetTaskId))
                        .ToList();

                    return new TaskBranchDto(
                        TaskId: q.TaskId,
                        TaskName: q.TaskName,
                        Title: q.Name,
                        TraderId: traderId,
                        MinLevel: q.MinLevel,
                        RequiredSide: q.RequiredSide,
                        PrerequisiteTaskIds: prereqs,
                        StartRequirements: q.StartRequirements,
                        StartingItems: q.StartingItems,
                        Rewards: mergedRewards,
                        FailRewards: q.FailRewards,
                        CompletionState: "Unknown",
                        AcceptDelaySecondsMin: q.AcceptDelaySecondsMin,
                        AcceptDelaySecondsMax: q.AcceptDelaySecondsMax,
                        LeadsTo: leadsTo,
                        UnlockedBy: unlockedBy,
                        LinkedOtherTraderTasks: linked,
                        Objectives: objectives,
                        FailConditions: failConditions,
                        FailRules: activeFailRules,
                        Event: q.Event,
                        IsModded: q.IsModded,
                        RequiredKeys: requiredKeys,
                        Description: q.Description,
                        TaskType: q.TaskType,
                        ChainId: q.ChainId,
                        ChainName: q.ChainName,
                        StoryImpacts: impacts?.GetValueOrDefault(q.TaskId),
                        QuestPool: q.QuestPool);
                }).ToList();

                return new TaskTreeTraderDto(TraderId: traderId, Name: traderName, Tasks: branches);
            })
            .ToList();

        static bool IsUnresolvedConditionNodeMap(MapRefDto? map)
        {
            if (map is null)
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(map.Id) || map.Ids is { Count: > 0 })
            {
                return false;
            }

            return map.Source is MapSource.Unresolved or MapSource.CatalogUnavailable;
        }

        static (int TotalCount, int UnresolvedCount) CountConditionNodes(IReadOnlyList<TaskConditionNodeDto> nodes)
        {
            var totalCount = 0;
            var unresolvedCount = 0;
            var stack = new Stack<TaskConditionNodeDto>(nodes);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                totalCount++;
                if (IsUnresolvedConditionNodeMap(n.Map))
                {
                    unresolvedCount++;
                }

                for (var i = 0; i < n.Children.Count; i++)
                {
                    stack.Push(n.Children[i]);
                }
            }

            return (totalCount, unresolvedCount);
        }

        var objectiveCount = 0;
        var unresolvedLeafCount = 0;
        foreach (var trader in traders)
        {
            foreach (var task in trader.Tasks)
            {
                var (taskObjectives, taskUnresolved) = CountConditionNodes(task.Objectives);
                objectiveCount += taskObjectives;
                unresolvedLeafCount += taskUnresolved;
            }
        }

        var taskCount = traders.Sum(t => t.Tasks.Count);

        return new TaskTreeIndexResponseDto(
            ApiVersion: CurrentTreeApiVersion,
            IndexVersion: index.IndexVersion,
            GeneratedAtUtc: index.GeneratedAtUtc,
            BuildDurationMs: buildDurationMs,
            Stats: new TaskTreeIndexStatsDto(traders.Count, taskCount, objectiveCount, unresolvedLeafCount: unresolvedLeafCount),
            Traders: traders);
    }

    internal static IReadOnlyList<string>? ResolveKillTargets(TaskIndexObjectiveLeafDto leaf)
    {
        if (!string.Equals(leaf.ConditionType, "Kills", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(leaf.ConditionType, "Shots", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (leaf.BotRoles is { Count: > 0 })
        {
            var roles = new List<string>(leaf.BotRoles.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawRole in leaf.BotRoles)
            {
                if (string.IsNullOrWhiteSpace(rawRole))
                {
                    continue;
                }

                var trimmedRole = rawRole.Trim();
                if (!string.Equals(trimmedRole, "Any", StringComparison.OrdinalIgnoreCase)
                    && seen.Add(trimmedRole))
                {
                    roles.Add(trimmedRole);
                }
            }

            if (roles.Count > 0)
            {
                return roles;
            }
        }

        if (!string.IsNullOrWhiteSpace(leaf.Target))
        {
            var trimmedTarget = leaf.Target.Trim();
            if (!string.Equals(trimmedTarget, "Any", StringComparison.OrdinalIgnoreCase))
            {
                return [trimmedTarget];
            }
        }

        return null;
    }

    internal static int? ResolveAvailableAfterSeconds(
        IReadOnlyList<TaskStartRequirementDto>? startRequirements,
        string? sourceTaskId)
        => ResolveAvailableAfterSecondsRange(startRequirements, sourceTaskId).Min;

    internal static (int? Min, int? Max) ResolveAvailableAfterSecondsRange(
        IReadOnlyList<TaskStartRequirementDto>? startRequirements,
        string? sourceTaskId)
    {
        if (startRequirements is null || startRequirements.Count == 0 || string.IsNullOrWhiteSpace(sourceTaskId))
        {
            return (null, null);
        }

        int? resolvedMin = null;
        int? resolvedMax = null;
        foreach (var req in startRequirements)
        {
            if (req is null
                || string.Equals(req.Kind, TaskExclusion.Kind, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(req.TaskId, sourceTaskId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var min = req.AvailableAfterSecondsMin;
            if (min is not > 0)
            {
                continue;
            }

            var max = req.AvailableAfterSecondsMax is > 0
                ? Math.Max(min.Value, req.AvailableAfterSecondsMax.Value)
                : min.Value;
            resolvedMin = resolvedMin.HasValue ? Math.Max(resolvedMin.Value, min.Value) : min.Value;
            resolvedMax = resolvedMax.HasValue ? Math.Max(resolvedMax.Value, max) : max;
        }

        var effectiveMax = resolvedMin.HasValue && resolvedMax.HasValue && resolvedMax.Value > resolvedMin.Value
            ? resolvedMax
            : null;
        return (resolvedMin, effectiveMax);
    }

    internal static string InferTrigger(IReadOnlyList<int>? statuses)
    {
        if (statuses is null || statuses.Count == 0)
        {
            return "Unknown";
        }

        var hasStarted = statuses.Contains((int)TaskStatus.Started);
        var hasAvailableForFinish = statuses.Contains((int)TaskStatus.AvailableForFinish);
        var hasSuccess = statuses.Contains((int)TaskStatus.Success);
        var hasFail = statuses.Contains((int)TaskStatus.Fail);

        if ((hasStarted || hasAvailableForFinish) && hasSuccess && hasFail)
        {
            return "OnAcceptCompleteOrFail";
        }

        if ((hasStarted || hasAvailableForFinish) && hasSuccess)
        {
            return "OnAcceptOrComplete";
        }

        if (hasSuccess && hasFail)
        {
            return "OnCompleteOrFail";
        }

        if (hasSuccess)
        {
            return "OnComplete";
        }

        if (hasFail)
        {
            return "OnFail";
        }

        if (hasStarted || hasAvailableForFinish)
        {
            return "OnAccept";
        }

        return "Unknown";
    }

    private static int RequiredSideSortKey(string requiredSide)
    {
        return requiredSide.ToLowerInvariant() switch
        {
            "pmc" => 0,
            "bear" => 1,
            "usec" => 2,
            _ => 9,
        };
    }
}
