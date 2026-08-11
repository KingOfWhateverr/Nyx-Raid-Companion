using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestGraphExtractionService
{
    private static readonly QuestGraphTraderBandPlanner TraderBandPlanner = new();

    internal static GraphBuildData Build(IReadOnlyList<QuestTreeTraderDto> traders)
    {
        var questById = BuildGraphQuestIndex(traders);
        var outgoing = BuildOutgoingEdges(questById, out var indegree);
        var topo = BuildTopologicalOrder(questById.Keys, outgoing, indegree);
        var depth = ComputeDepths(topo, questById);
        var maxDepth = depth.Count == 0 ? 0 : depth.Values.Max();
        var sameTraderOutgoing = BuildSameTraderOutgoingEdges(questById);
        var sameTraderIncoming = BuildSameTraderIncomingEdges(questById);
        var placementData = TraderBandPlanner.BuildPlacementPlans(traders, questById, sameTraderIncoming, sameTraderOutgoing, depth);
        var depthBuckets = TraderBandPlanner.BuildDepthBuckets(questById.Values, depth, placementData.PlacementsByQuestId, sameTraderOutgoing);

        return new GraphBuildData(
            QuestById: questById,
            Outgoing: outgoing,
            Topo: topo,
            MaxDepth: maxDepth,
            SameTraderOutgoing: sameTraderOutgoing,
            SameTraderIncoming: sameTraderIncoming,
            PlacementsByQuestId: placementData.PlacementsByQuestId,
            MaxAbsRailByTrader: placementData.MaxAbsRailByTrader,
            DepthBuckets: depthBuckets);
    }

    private static Dictionary<string, GraphQuest> BuildGraphQuestIndex(IReadOnlyList<QuestTreeTraderDto> traders)
    {
        var questById = new Dictionary<string, GraphQuest>(StringComparer.OrdinalIgnoreCase);

        foreach (var trader in traders)
        {
            var traderName = string.IsNullOrWhiteSpace(trader.Name) ? "(Unknown trader)" : trader.Name!;
            foreach (var quest in trader.Quests)
            {
                if (string.IsNullOrWhiteSpace(quest.QuestId) || questById.ContainsKey(quest.QuestId))
                {
                    continue;
                }

                questById[quest.QuestId] = new GraphQuest(
                    quest.QuestId,
                    quest.Title ?? "(Unknown quest)",
                    quest.TraderId,
                    traderName,
                    quest.MinLevel,
                    quest.PrerequisiteQuestIds ?? Array.Empty<string>(),
                    quest.AcceptDelaySecondsMin,
                    quest.AcceptDelaySecondsMax,
                    quest.Event);
            }
        }

        return questById;
    }

    private static Dictionary<string, List<string>> BuildOutgoingEdges(
        IReadOnlyDictionary<string, GraphQuest> questById,
        out Dictionary<string, int> indegree)
    {
        indegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var outgoing = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var questId in questById.Keys)
        {
            indegree[questId] = 0;
            outgoing[questId] = new List<string>();
        }

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrereqIds)
            {
                if (!questById.ContainsKey(prerequisiteId))
                {
                    continue;
                }

                outgoing[prerequisiteId].Add(quest.QuestId);
                indegree[quest.QuestId] = indegree[quest.QuestId] + 1;
            }
        }

        return outgoing;
    }

    private static List<string> BuildTopologicalOrder(
        IEnumerable<string> questIds,
        IReadOnlyDictionary<string, List<string>> outgoing,
        IReadOnlyDictionary<string, int> indegree)
    {
        var ready = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in indegree)
        {
            if (kvp.Value == 0)
            {
                ready.Add(kvp.Key);
            }
        }

        var topo = new List<string>();
        var indegreeWork = new Dictionary<string, int>(indegree, StringComparer.OrdinalIgnoreCase);

        while (ready.Count > 0)
        {
            var node = ready.Min!;
            ready.Remove(node);
            topo.Add(node);

            foreach (var target in outgoing[node])
            {
                indegreeWork[target] = indegreeWork[target] - 1;
                if (indegreeWork[target] == 0)
                {
                    ready.Add(target);
                }
            }
        }

        if (topo.Count < indegree.Count)
        {
            foreach (var questId in questIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
            {
                if (!topo.Contains(questId, StringComparer.OrdinalIgnoreCase))
                {
                    topo.Add(questId);
                }
            }
        }

        return topo;
    }

    private static Dictionary<string, int> ComputeDepths(
        IReadOnlyList<string> topo,
        IReadOnlyDictionary<string, GraphQuest> questById)
    {
        const int levelBucketSize = 5;

        static int LevelBucket(int? minLevel)
            => !minLevel.HasValue || minLevel.Value <= 0 ? 0 : (minLevel.Value - 1) / levelBucketSize;

        var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var questId in topo)
        {
            var quest = questById[questId];
            var value = 0;

            foreach (var prerequisiteId in quest.PrereqIds)
            {
                if (!questById.ContainsKey(prerequisiteId))
                {
                    continue;
                }

                var prerequisiteDepth = depth.TryGetValue(prerequisiteId, out var existing) ? existing : 0;
                value = Math.Max(value, prerequisiteDepth + 1);
            }

            value = Math.Max(value, LevelBucket(quest.MinLevel));
            depth[questId] = value;
        }

        return depth;
    }

    private static Dictionary<string, List<string>> BuildSameTraderOutgoingEdges(IReadOnlyDictionary<string, GraphQuest> questById)
    {
        var outgoingSameTrader = questById.Keys.ToDictionary(id => id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrereqIds)
            {
                if (!questById.TryGetValue(prerequisiteId, out var prerequisiteQuest)
                    || !string.Equals(prerequisiteQuest.TraderId, quest.TraderId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                outgoingSameTrader[prerequisiteId].Add(quest.QuestId);
            }
        }

        return outgoingSameTrader;
    }

    private static Dictionary<string, List<string>> BuildSameTraderIncomingEdges(IReadOnlyDictionary<string, GraphQuest> questById)
    {
        var incomingSameTrader = questById.Keys.ToDictionary(id => id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrereqIds)
            {
                if (!questById.TryGetValue(prerequisiteId, out var prerequisiteQuest)
                    || !string.Equals(prerequisiteQuest.TraderId, quest.TraderId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                incomingSameTrader[quest.QuestId].Add(prerequisiteId);
            }
        }

        return incomingSameTrader;
    }
}
