using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Traders;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexTreeBuilder
{
    private const string CurrentTreeApiVersion = QuestBoardVersions.ApiVersion;

    private readonly QuestIndexRewardExtractor _rewardExtractor;
    private readonly TraderQuestAssortUnlockIndex _questAssortUnlockIndex;
    private readonly TraderQuestServiceUnlockIndex _questServiceUnlockIndex;
    private readonly HideoutQuestProductionUnlockIndex _questProductionUnlockIndex;
    private readonly QuestKeyCatalog? _questKeyCatalog;
    private readonly SptDisplayNameResolver? _displayNameResolver;

    public QuestIndexTreeBuilder(
        QuestIndexRewardExtractor rewardExtractor,
        TraderQuestAssortUnlockIndex questAssortUnlockIndex,
        TraderQuestServiceUnlockIndex questServiceUnlockIndex,
        HideoutQuestProductionUnlockIndex questProductionUnlockIndex,
        QuestKeyCatalog? questKeyCatalog = null,
        SptDisplayNameResolver? displayNameResolver = null)
    {
        _rewardExtractor = rewardExtractor;
        _questAssortUnlockIndex = questAssortUnlockIndex;
        _questServiceUnlockIndex = questServiceUnlockIndex;
        _questProductionUnlockIndex = questProductionUnlockIndex;
        _questKeyCatalog = questKeyCatalog;
        _displayNameResolver = displayNameResolver;
    }

    public QuestTreeIndexResponseDto BuildTreeFromIndex(QuestIndexResponseDto index, long buildDurationMs)
    {
        _questProductionUnlockIndex.Refresh();
        var quests = index.Quests;

        var questTraderById = quests
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
            .ToDictionary(q => q.QuestId, q => q.TraderId, StringComparer.OrdinalIgnoreCase);

        var prereqEdgesBySource = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var prereqEdgesByTarget = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesBySource = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);
        var failEdgesByTarget = new Dictionary<string, List<QuestLinkDtoV2>>(StringComparer.OrdinalIgnoreCase);

        void AddEdge(
            Dictionary<string, List<QuestLinkDtoV2>> bySource,
            Dictionary<string, List<QuestLinkDtoV2>> byTarget,
            string sourceId,
            string targetId,
            string trigger,
            IReadOnlyList<int>? statuses,
            int? availableAfterSeconds = null)
        {
            var targetTrader = questTraderById.TryGetValue(targetId, out var t) ? t : null;
            var edge = new QuestLinkDtoV2(trigger, sourceId, targetId, targetTrader, statuses, availableAfterSeconds);

            if (!bySource.TryGetValue(sourceId, out var sList))
            {
                sList = new List<QuestLinkDtoV2>();
                bySource[sourceId] = sList;
            }
            sList.Add(edge);

            if (!byTarget.TryGetValue(targetId, out var tList))
            {
                tList = new List<QuestLinkDtoV2>();
                byTarget[targetId] = tList;
            }
            tList.Add(edge);
        }

        foreach (var q in quests)
        {
            foreach (var link in q.Links)
            {
                if (string.IsNullOrWhiteSpace(link.TargetQuestId))
                {
                    continue;
                }

                if (string.Equals(link.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                {
                    var availableAfterSeconds = ResolveAvailableAfterSeconds(q.StartRequirements, link.TargetQuestId);
                    AddEdge(
                        prereqEdgesBySource,
                        prereqEdgesByTarget,
                        link.TargetQuestId,
                        q.QuestId,
                        InferTrigger(link.TargetStatuses),
                        link.TargetStatuses,
                        availableAfterSeconds);
                }
                else if (string.Equals(link.Kind, "FailsWhenTargetStatus", StringComparison.OrdinalIgnoreCase))
                {
                    AddEdge(
                        failEdgesBySource,
                        failEdgesByTarget,
                        link.TargetQuestId,
                        q.QuestId,
                        InferTrigger(link.TargetStatuses),
                        link.TargetStatuses);
                }
            }
        }

        static IReadOnlyList<QuestLinkDtoV2> GetEdges(Dictionary<string, List<QuestLinkDtoV2>> dict, string questId)
            => dict.TryGetValue(questId, out var list) ? list : Array.Empty<QuestLinkDtoV2>();

        var prereqIdsByQuestId = quests
            .ToDictionary(
                q => q.QuestId,
                q => q.Links
                    .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.TargetQuestId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var depthByQuestId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int ComputeDepth(string questId)
        {
            if (depthByQuestId.TryGetValue(questId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(questId))
            {
                return depthByQuestId[questId] = 9999;
            }

            var prereqs = prereqIdsByQuestId.TryGetValue(questId, out var list) ? list : null;
            var depth = 0;
            if (prereqs is not null && prereqs.Count > 0)
            {
                depth = 1 + prereqs.Select(ComputeDepth).DefaultIfEmpty(0).Max();
            }

            visiting.Remove(questId);
            depthByQuestId[questId] = depth;
            return depth;
        }

        foreach (var q in quests)
        {
            if (!string.IsNullOrWhiteSpace(q.QuestId))
            {
                ComputeDepth(q.QuestId);
            }
        }

        var traders = quests
            .GroupBy(q => q.TraderId ?? "<missing-trader>", StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var traderId = g.Key;
                var traderName = g.Select(x => x.TraderName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                var traderQuests = g.ToList();
                var traderQuestById = traderQuests
                    .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
                    .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

                var indegree = traderQuests.ToDictionary(q => q.QuestId, _ => 0, StringComparer.OrdinalIgnoreCase);
                var outgoing = traderQuests.ToDictionary(q => q.QuestId, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

                foreach (var q in traderQuests)
                {
                    var prereqsAll = prereqIdsByQuestId.TryGetValue(q.QuestId, out var list) ? list : null;
                    if (prereqsAll is null || prereqsAll.Count == 0)
                    {
                        continue;
                    }

                    foreach (var prereqId in prereqsAll)
                    {
                        if (!traderQuestById.ContainsKey(prereqId))
                        {
                            continue;
                        }

                        outgoing[prereqId].Add(q.QuestId);
                        indegree[q.QuestId] = indegree[q.QuestId] + 1;
                    }
                }

                int GlobalDepth(QuestIndexQuestDto q) => depthByQuestId.TryGetValue(q.QuestId, out var d) ? d : 9999;

                int CompareReady(QuestIndexQuestDto a, QuestIndexQuestDto b)
                {
                    var cmp = (a.MinLevel ?? 0).CompareTo(b.MinLevel ?? 0);
                    if (cmp != 0) return cmp;

                    cmp = GlobalDepth(a).CompareTo(GlobalDepth(b));
                    if (cmp != 0) return cmp;

                    cmp = RequiredSideSortKey(a.RequiredSide).CompareTo(RequiredSideSortKey(b.RequiredSide));
                    if (cmp != 0) return cmp;

                    cmp = string.Compare(a.Name ?? a.QuestId, b.Name ?? b.QuestId, StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;

                    return string.Compare(a.QuestId, b.QuestId, StringComparison.OrdinalIgnoreCase);
                }

                var ready = new SortedSet<QuestIndexQuestDto>(Comparer<QuestIndexQuestDto>.Create(CompareReady));
                foreach (var quest in traderQuests)
                {
                    if (indegree.TryGetValue(quest.QuestId, out var d) && d == 0)
                    {
                        ready.Add(quest);
                    }
                }

                var orderedQuests = new List<QuestIndexQuestDto>(traderQuests.Count);
                var emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                while (ready.Count > 0)
                {
                    var next = ready.Min!;
                    ready.Remove(next);

                    if (!emitted.Add(next.QuestId))
                    {
                        continue;
                    }

                    orderedQuests.Add(next);

                    foreach (var dst in outgoing[next.QuestId])
                    {
                        indegree[dst] = indegree[dst] - 1;
                        if (indegree[dst] == 0 && traderQuestById.TryGetValue(dst, out var dstReady) && !emitted.Contains(dstReady.QuestId))
                        {
                            ready.Add(dstReady);
                        }
                    }
                }

                if (orderedQuests.Count < traderQuests.Count)
                {
                    var remaining = traderQuests
                        .Where(q => !emitted.Contains(q.QuestId))
                        .ToList();
                    remaining.Sort(CompareReady);
                    orderedQuests.AddRange(remaining);
                }

                var branches = orderedQuests.Select(q =>
                {
                    var prereqs = q.Links
                        .Where(l => string.Equals(l.Kind, "Prerequisite", StringComparison.OrdinalIgnoreCase))
                        .Select(l => l.TargetQuestId)
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var mapFallback = q.DisplayLocation.Map;

                    static int CompareNode(QuestConditionNodeDto a, QuestConditionNodeDto b)
                    {
                        var ai = a.ConditionIndex ?? int.MaxValue;
                        var bi = b.ConditionIndex ?? int.MaxValue;
                        var c = ai.CompareTo(bi);
                        return c != 0 ? c : string.Compare(a.ConditionId, b.ConditionId, StringComparison.OrdinalIgnoreCase);
                    }

                    static void SortRecursive(List<QuestConditionNodeDto> nodes)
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

                    List<QuestConditionNodeDto> BuildRoots(IReadOnlyList<QuestIndexObjectiveDto> objectiveDtos)
                    {
                        var flatLeaves = objectiveDtos.SelectMany(o => o.Leaves.Select(l => (Leaf: l, RootConditionId: o.RootConditionId))).ToList();
                        var nodeByConditionId = new Dictionary<string, QuestConditionNodeDto>(StringComparer.OrdinalIgnoreCase);

                        foreach (var x in flatLeaves)
                        {
                            var key = x.Leaf.ConditionId;
                            if (string.IsNullOrWhiteSpace(key) || nodeByConditionId.ContainsKey(key))
                            {
                                continue;
                            }

                            nodeByConditionId[key] = new QuestConditionNodeDto(
                                ObjectiveId: x.Leaf.ObjectiveId,
                                ConditionId: x.Leaf.ConditionId,
                                RootConditionId: x.RootConditionId,
                                QuestId: q.QuestId,
                                Map: x.Leaf.Map ?? mapFallback,
                                QuestType: x.Leaf.ConditionType,
                                TargetQuestId: x.Leaf.Target,
                                ConditionText: x.Leaf.ObjectiveText,
                                RequiredCount: x.Leaf.RequiredCount,
                                RequiredItems: x.Leaf.RequiredItems,
                                CompletionState: "Unknown",
                                ConditionIndex: x.Leaf.ConditionIndex,
                                ParentId: x.Leaf.ParentId,
                                VisibilityConditionTargets: x.Leaf.VisibilityConditionTargets ?? Array.Empty<string>(),
                                Children: new List<QuestConditionNodeDto>(),
                                WeaponAssembly: x.Leaf.WeaponAssembly,
                                RaidConstraints: x.Leaf.RaidConstraints,
                                ExitName: string.IsNullOrWhiteSpace(x.Leaf.ExitName) ? null : x.Leaf.ExitName.Trim());
                        }

                        var roots = new List<QuestConditionNodeDto>();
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
                    var failConditions = BuildRoots(q.FailObjectives);
                    var leadsTo = GetEdges(prereqEdgesBySource, q.QuestId);
                    var unlockedBy = GetEdges(prereqEdgesByTarget, q.QuestId);

                    var linked = new List<QuestLinkDtoV2>();
                    void AddLinked(IEnumerable<QuestLinkDtoV2> edges)
                    {
                        foreach (var e in edges)
                        {
                            var otherQuestId = string.Equals(e.SourceQuestId, q.QuestId, StringComparison.OrdinalIgnoreCase) ? e.TargetQuestId : e.SourceQuestId;
                            var otherTrader = questTraderById.TryGetValue(otherQuestId, out var t) ? t : null;
                            if (!string.IsNullOrWhiteSpace(otherTrader) && !string.Equals(otherTrader, traderId, StringComparison.OrdinalIgnoreCase))
                            {
                                linked.Add(e);
                            }
                        }
                    }

                    AddLinked(GetEdges(failEdgesBySource, q.QuestId));
                    AddLinked(GetEdges(failEdgesByTarget, q.QuestId));
                    AddLinked(leadsTo);
                    AddLinked(unlockedBy);

                    linked = linked
                        .GroupBy(e => $"{e.Trigger}:{e.SourceQuestId}->{e.TargetQuestId}", StringComparer.OrdinalIgnoreCase)
                        .Select(x => x.First())
                        .ToList();

                    var derivedAssortRewards = _questAssortUnlockIndex.GetRewardsForQuest(q.QuestId);
                    var derivedServiceRewards = _questServiceUnlockIndex.GetRewardsForQuest(q.QuestId);
                    var derivedProductionRewards = _questProductionUnlockIndex.GetRewardsForQuest(q.QuestId);
                    var mergedRewards = _rewardExtractor.MergeRewards(q.Rewards, derivedAssortRewards, derivedServiceRewards, derivedProductionRewards);
                    var requiredKeys = _questKeyCatalog?.GetRequirementsForQuest(q.QuestId, _displayNameResolver);
                    if (requiredKeys is { Count: 0 })
                    {
                        requiredKeys = null;
                    }

                    return new QuestBranchDto(
                        QuestId: q.QuestId,
                        QuestName: q.QuestName,
                        Title: q.Name,
                        TraderId: traderId,
                        MinLevel: q.MinLevel,
                        RequiredSide: q.RequiredSide,
                        PrerequisiteQuestIds: prereqs,
                        StartRequirements: q.StartRequirements,
                        StartingItems: q.StartingItems,
                        Rewards: mergedRewards,
                        FailRewards: q.FailRewards,
                        CompletionState: "Unknown",
                        AcceptDelaySecondsMin: q.AcceptDelaySecondsMin,
                        AcceptDelaySecondsMax: q.AcceptDelaySecondsMax,
                        LeadsTo: leadsTo,
                        UnlockedBy: unlockedBy,
                        LinkedOtherTraderQuests: linked,
                        Objectives: objectives,
                        FailConditions: failConditions,
                        FailRules: q.FailRules,
                        Event: q.Event,
                        IsModded: q.IsModded,
                        RequiredKeys: requiredKeys);
                }).ToList();

                return new QuestTreeTraderDto(TraderId: traderId, Name: traderName, Quests: branches);
            })
            .ToList();

        static int CountConditionNodes(IReadOnlyList<QuestConditionNodeDto> nodes)
        {
            var count = 0;
            var stack = new Stack<QuestConditionNodeDto>(nodes);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                count++;
                for (var i = 0; i < n.Children.Count; i++)
                {
                    stack.Push(n.Children[i]);
                }
            }

            return count;
        }

        var objectiveCount = traders.Sum(t => t.Quests.Sum(q => CountConditionNodes(q.Objectives)));
        var questCount = traders.Sum(t => t.Quests.Count);

        return new QuestTreeIndexResponseDto(
            ApiVersion: CurrentTreeApiVersion,
            IndexVersion: index.IndexVersion,
            GeneratedAtUtc: index.GeneratedAtUtc,
            BuildDurationMs: buildDurationMs,
            Stats: new QuestTreeIndexStatsDto(traders.Count, questCount, objectiveCount, unresolvedLeafCount: 0),
            Traders: traders);
    }

    internal static int? ResolveAvailableAfterSeconds(
        IReadOnlyList<QuestStartRequirementDto>? startRequirements,
        string? sourceQuestId)
    {
        if (startRequirements is null || startRequirements.Count == 0 || string.IsNullOrWhiteSpace(sourceQuestId))
        {
            return null;
        }

        int? resolved = null;
        foreach (var req in startRequirements)
        {
            if (req is null ||
                !string.Equals(req.QuestId, sourceQuestId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var seconds = req.AvailableAfterSecondsMin ?? req.AvailableAfterSecondsMax;
            if (seconds is > 0)
            {
                resolved = resolved.HasValue ? Math.Max(resolved.Value, seconds.Value) : seconds.Value;
            }
        }

        return resolved;
    }

    internal static string InferTrigger(IReadOnlyList<int>? statuses)
    {
        if (statuses is null || statuses.Count == 0)
        {
            return "Unknown";
        }

        var has2 = statuses.Contains(2);
        var has3 = statuses.Contains(3);
        var has4 = statuses.Contains(4);
        var has5 = statuses.Contains(5);

        if (has2 && has4)
        {
            return "OnAcceptOrComplete";
        }

        if (has4 && has5)
        {
            return "OnCompleteOrFail";
        }

        if (has4)
        {
            return "OnComplete";
        }

        if (has5)
        {
            return "OnFail";
        }

        if (has2 || has3)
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
