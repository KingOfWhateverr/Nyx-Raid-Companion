using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardGlobalGraphViewModelBuilder
{
    internal const string CollectorQuestId = "5c51aac186f77432ea65c552";
    internal const string NetworkProviderPart1QuestId = "625d6ff5ddc94657c21a1625";

    private const int MarginX = 26;
    private const int NodeWidth = 320;
    private const int NodeHeight = 54;
    private const int ColumnGap = 18;
    private const int LaneGap = 54;
    private const int RowHeight = 74;
    private const int BandPadding = 24;
    private const int MinLaneColumns = 3;
    private const int MaxLaneColumns = 10;

    internal QuestBoardGlobalGraphRenderModel Build(QuestTreeIndexResponseDto snapshot)
    {
        var traders = OrderTraders(snapshot);
        var graph = BuildGraphData(traders);
        var layout = BuildLayout(traders, graph);

        return new QuestBoardGlobalGraphRenderModel(
            Lanes: layout.Lanes,
            Dividers: BuildDividerModels(layout.Lanes, layout.SvgHeight),
            Edges: BuildEdgeModels(graph.QuestById, graph.Outgoing, layout.Positions),
            Nodes: BuildNodeModels(graph.Topo, graph.QuestById, layout.Positions),
            Metadata: BuildMetadata(graph.QuestById, graph.Outgoing),
            SvgWidth: layout.SvgWidth,
            SvgHeight: layout.SvgHeight);
    }

    private static List<QuestTreeTraderDto> OrderTraders(QuestTreeIndexResponseDto snapshot)
        => snapshot.Traders
            .OrderBy(t => QuestBoardRenderHelpers.TraderUiOrderIndex(t.TraderId))
            .ThenBy(t => t.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.TraderId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static GraphBuildData BuildGraphData(IReadOnlyList<QuestTreeTraderDto> traders)
    {
        var questById = BuildGraphQuestIndex(traders);
        var outgoing = BuildOutgoingEdges(questById, out var indegree);
        var topo = BuildTopologicalOrder(questById.Keys, outgoing, indegree);
        var depth = ComputeDepths(topo, questById);
        var maxDepth = depth.Count == 0 ? 0 : depth.Values.Max();
        var nodesByDepthByTrader = GroupNodesByDepthAndTrader(questById.Values, depth, maxDepth);
        var outgoingSameTrader = BuildSameTraderOutgoingEdges(questById);

        SortDepthBuckets(nodesByDepthByTrader, outgoingSameTrader);

        return new GraphBuildData(
            QuestById: questById,
            Outgoing: outgoing,
            Topo: topo,
            Depth: depth,
            MaxDepth: maxDepth,
            NodesByDepthByTrader: nodesByDepthByTrader);
    }

    private static GraphLayoutData BuildLayout(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph)
    {
        var laneColumnsByTrader = ComputeLaneColumns(traders, graph.QuestById);
        var bandHeights = ComputeBandHeights(traders, graph.NodesByDepthByTrader, laneColumnsByTrader, graph.MaxDepth);
        var baseYByDepth = ComputeBaseY(bandHeights);
        var laneXByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lanes = BuildLaneModels(traders, laneColumnsByTrader, laneXByTrader);
        var positions = BuildPositions(
            traders,
            graph.NodesByDepthByTrader,
            laneColumnsByTrader,
            laneXByTrader,
            baseYByDepth,
            graph.MaxDepth);

        return new GraphLayoutData(
            Lanes: lanes,
            Positions: positions,
            SvgWidth: ComputeSvgWidth(lanes),
            SvgHeight: ComputeSvgHeight(baseYByDepth, bandHeights));
    }

    private static int ComputeSvgWidth(IReadOnlyList<QuestBoardGlobalGraphLaneModel> lanes)
        => lanes.Count == 0
            ? MarginX * 2
            : lanes[^1].LaneX + lanes[^1].LaneWidth + MarginX;

    private static int ComputeSvgHeight(IReadOnlyList<int> baseYByDepth, IReadOnlyList<int> bandHeights)
        => (baseYByDepth.Count == 0 ? 60 : baseYByDepth[^1] + bandHeights[^1]) + 26;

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
                    quest.Rewards ?? Array.Empty<QuestRewardDto>(),
                    BuildGraphObjectives(quest.Objectives),
                    BuildGraphObjectives(quest.FailConditions));
            }
        }

        return questById;
    }

    private static List<GraphObjective> BuildGraphObjectives(IReadOnlyList<QuestConditionNodeDto>? objectives)
        => QuestBoardViewModelShared.FlattenObjectives(objectives)
            .Select(objective => new GraphObjective(
                MapName: QuestBoardViewModelShared.ResolveObjectiveMapName(objective.Map),
                QuestType: objective.QuestType,
                ConditionText: objective.ConditionText,
                CompletionState: objective.CompletionState))
            .ToList();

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

    private static Dictionary<int, Dictionary<string, List<GraphQuest>>> GroupNodesByDepthAndTrader(
        IEnumerable<GraphQuest> quests,
        IReadOnlyDictionary<string, int> depth,
        int maxDepth)
    {
        var result = new Dictionary<int, Dictionary<string, List<GraphQuest>>>();
        for (var d = 0; d <= maxDepth; d++)
        {
            result[d] = new Dictionary<string, List<GraphQuest>>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (var quest in quests)
        {
            var questDepth = depth[quest.QuestId];
            if (!result[questDepth].TryGetValue(quest.TraderId, out var list))
            {
                list = new List<GraphQuest>();
                result[questDepth][quest.TraderId] = list;
            }

            list.Add(quest);
        }

        return result;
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

    private static void SortDepthBuckets(
        Dictionary<int, Dictionary<string, List<GraphQuest>>> nodesByDepthByTrader,
        IReadOnlyDictionary<string, List<string>> outgoingSameTrader)
    {
        var metrics = new GraphPathMetrics(outgoingSameTrader);

        foreach (var depthEntry in nodesByDepthByTrader)
        {
            foreach (var traderId in depthEntry.Value.Keys.ToList())
            {
                depthEntry.Value[traderId] = depthEntry.Value[traderId]
                    .OrderByDescending(q => metrics.ComputeLongestPath(q.QuestId))
                    .ThenByDescending(q => metrics.ComputeDescendantCount(q.QuestId))
                    .ThenBy(q => q.MinLevel ?? int.MaxValue)
                    .ThenBy(q => q.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
    }

    private static Dictionary<string, int> ComputeLaneColumns(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, GraphQuest> questById)
    {
        var rootCountByTrader = traders.ToDictionary(t => t.TraderId, _ => 0, StringComparer.OrdinalIgnoreCase);

        foreach (var quest in questById.Values)
        {
            var hasAnyPrereqInGraph = quest.PrereqIds.Any(questById.ContainsKey);
            if (!hasAnyPrereqInGraph)
            {
                rootCountByTrader[quest.TraderId] = rootCountByTrader.TryGetValue(quest.TraderId, out var count) ? count + 1 : 1;
            }
        }

        return traders.ToDictionary(
            trader => trader.TraderId,
            trader => Math.Clamp(rootCountByTrader.TryGetValue(trader.TraderId, out var roots) ? roots : 0, MinLaneColumns, MaxLaneColumns),
            StringComparer.OrdinalIgnoreCase);
    }

    private static List<int> ComputeBandHeights(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<int, Dictionary<string, List<GraphQuest>>> nodesByDepthByTrader,
        IReadOnlyDictionary<string, int> laneColsByTrader,
        int maxDepth)
    {
        var bandHeights = new List<int>(capacity: maxDepth + 1);
        for (var depth = 0; depth <= maxDepth; depth++)
        {
            var maxRowsNeeded = 1;
            foreach (var trader in traders)
            {
                var columns = laneColsByTrader[trader.TraderId];
                var count = nodesByDepthByTrader[depth].TryGetValue(trader.TraderId, out var list) ? list.Count : 0;
                count = Math.Max(count, 1);
                maxRowsNeeded = Math.Max(maxRowsNeeded, (count + columns - 1) / columns);
            }

            bandHeights.Add((maxRowsNeeded * RowHeight) + BandPadding);
        }

        return bandHeights;
    }

    private static List<int> ComputeBaseY(IReadOnlyList<int> bandHeights)
    {
        var values = new List<int>(bandHeights.Count);
        var cursor = 60;
        foreach (var bandHeight in bandHeights)
        {
            values.Add(cursor);
            cursor += bandHeight;
        }

        return values;
    }

    private static List<QuestBoardGlobalGraphLaneModel> BuildLaneModels(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, int> laneColsByTrader,
        IDictionary<string, int> laneXByTrader)
    {
        var lanes = new List<QuestBoardGlobalGraphLaneModel>(traders.Count);
        var xCursor = MarginX;

        foreach (var trader in traders)
        {
            var laneWidth = (laneColsByTrader[trader.TraderId] * NodeWidth) + ((laneColsByTrader[trader.TraderId] - 1) * ColumnGap);
            var headerX = xCursor + (laneWidth / 2);
            laneXByTrader[trader.TraderId] = xCursor;
            lanes.Add(new QuestBoardGlobalGraphLaneModel(
                TraderId: trader.TraderId,
                Label: string.IsNullOrWhiteSpace(trader.Name) ? "(Unknown trader)" : trader.Name!,
                HeaderX: headerX,
                LaneX: xCursor,
                LaneWidth: laneWidth,
                TraderSlug: QuestBoardViewModelShared.TraderCssSlug(trader.Name)));
            xCursor += laneWidth + LaneGap;
        }

        return lanes;
    }

    private static Dictionary<string, (int X, int Y)> BuildPositions(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<int, Dictionary<string, List<GraphQuest>>> nodesByDepthByTrader,
        IReadOnlyDictionary<string, int> laneColsByTrader,
        IReadOnlyDictionary<string, int> laneXByTrader,
        IReadOnlyList<int> baseY,
        int maxDepth)
    {
        var positions = new Dictionary<string, (int X, int Y)>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in traders)
        {
            var laneX = laneXByTrader[trader.TraderId];
            var laneColumns = laneColsByTrader[trader.TraderId];

            for (var depth = 0; depth <= maxDepth; depth++)
            {
                if (!nodesByDepthByTrader[depth].TryGetValue(trader.TraderId, out var quests))
                {
                    continue;
                }

                for (var index = 0; index < quests.Count; index++)
                {
                    var column = index % laneColumns;
                    var row = index / laneColumns;
                    positions[quests[index].QuestId] = (
                        laneX + (column * (NodeWidth + ColumnGap)),
                        baseY[depth] + (row * RowHeight));
                }
            }
        }

        return positions;
    }

    private static List<QuestBoardGlobalGraphNodeModel> BuildNodeModels(
        IReadOnlyList<string> topo,
        IReadOnlyDictionary<string, GraphQuest> questById,
        IReadOnlyDictionary<string, (int X, int Y)> positions)
    {
        var nodes = new List<QuestBoardGlobalGraphNodeModel>(topo.Count);
        foreach (var questId in topo)
        {
            if (!positions.TryGetValue(questId, out var position))
            {
                continue;
            }

            var quest = questById[questId];
            nodes.Add(new QuestBoardGlobalGraphNodeModel(
                QuestId: quest.QuestId,
                Title: QuestBoardViewModelShared.Trunc(quest.Title ?? "(Unknown quest)", 46),
                Meta: quest.MinLevel.HasValue
                    ? $"Lv {quest.MinLevel.Value.ToString(CultureInfo.InvariantCulture)}+"
                    : "Lv ?",
                IsCollector: string.Equals(quest.QuestId, CollectorQuestId, StringComparison.OrdinalIgnoreCase),
                IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(quest.QuestId),
                X: position.X,
                Y: position.Y,
                Width: NodeWidth,
                Height: NodeHeight,
                StatusBadgeX: position.X + 92,
                StatusBadgeY: position.Y + 46,
                EventBadgeX: position.X + NodeWidth - 62,
                EventBadgeY: position.Y + 6));
        }

        return nodes;
    }

    private static List<QuestBoardGlobalGraphEdgeModel> BuildEdgeModels(
        IReadOnlyDictionary<string, GraphQuest> questById,
        IReadOnlyDictionary<string, List<string>> outgoing,
        IReadOnlyDictionary<string, (int X, int Y)> positions)
    {
        var edges = new List<QuestBoardGlobalGraphEdgeModel>();
        foreach (var prerequisite in outgoing)
        {
            if (!positions.TryGetValue(prerequisite.Key, out var sourcePosition)
                || !questById.TryGetValue(prerequisite.Key, out var sourceQuest))
            {
                continue;
            }

            foreach (var targetQuestId in prerequisite.Value)
            {
                if (!positions.TryGetValue(targetQuestId, out var targetPosition)
                    || !questById.TryGetValue(targetQuestId, out var targetQuest))
                {
                    continue;
                }

                var edgeFlags = BuildEdgeFlags(prerequisite.Key, targetQuestId, sourceQuest, targetQuest);
                var curve = BuildEdgeCurve(sourcePosition, targetPosition);

                edges.Add(new QuestBoardGlobalGraphEdgeModel(
                    SourceQuestId: prerequisite.Key,
                    TargetQuestId: targetQuestId,
                    TraderSlug: QuestBoardViewModelShared.TraderCssSlug(sourceQuest.TraderName),
                    IsCollectorEdge: edgeFlags.IsCollectorEdge,
                    IsCollectorOwnerEdge: edgeFlags.IsCollectorOwnerEdge,
                    IsNetworkProviderEdge: edgeFlags.IsNetworkProviderEdge,
                    IsNetworkProviderOwnerEdge: edgeFlags.IsNetworkProviderOwnerEdge,
                    IsCrossTraderEdge: edgeFlags.IsCrossTraderEdge,
                    X1: curve.X1,
                    Y1: curve.Y1,
                    C1X: curve.C1X,
                    C1Y: curve.C1Y,
                    C2X: curve.C2X,
                    C2Y: curve.C2Y,
                    X2: curve.X2,
                    Y2: curve.Y2));
            }
        }

        return edges;
    }

    private static GraphEdgeFlags BuildEdgeFlags(string sourceQuestId, string targetQuestId, GraphQuest sourceQuest, GraphQuest targetQuest)
    {
        var isCollectorEdge = IsSpecialQuestEdge(sourceQuestId, targetQuestId, CollectorQuestId);
        var isNetworkProviderEdge = IsSpecialQuestEdge(sourceQuestId, targetQuestId, NetworkProviderPart1QuestId);

        return new GraphEdgeFlags(
            IsCollectorEdge: isCollectorEdge,
            IsCollectorOwnerEdge: isCollectorEdge && IsOwnerEdge(targetQuestId, CollectorQuestId, sourceQuest, targetQuest, "Fence"),
            IsNetworkProviderEdge: isNetworkProviderEdge,
            IsNetworkProviderOwnerEdge: isNetworkProviderEdge && IsOwnerEdge(targetQuestId, NetworkProviderPart1QuestId, sourceQuest, targetQuest, "Mechanic"),
            IsCrossTraderEdge: !string.Equals(sourceQuest.TraderId, targetQuest.TraderId, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSpecialQuestEdge(string sourceQuestId, string targetQuestId, string specialQuestId)
        => string.Equals(targetQuestId, specialQuestId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(sourceQuestId, specialQuestId, StringComparison.OrdinalIgnoreCase);

    private static bool IsOwnerEdge(
        string targetQuestId,
        string specialQuestId,
        GraphQuest sourceQuest,
        GraphQuest targetQuest,
        string ownerTraderName)
    {
        var ownerQuest = string.Equals(targetQuestId, specialQuestId, StringComparison.OrdinalIgnoreCase)
            ? sourceQuest
            : targetQuest;

        return string.Equals(ownerQuest.TraderName, ownerTraderName, StringComparison.OrdinalIgnoreCase);
    }

    private static GraphEdgeCurve BuildEdgeCurve((int X, int Y) sourcePosition, (int X, int Y) targetPosition)
    {
        var x1 = sourcePosition.X + (NodeWidth / 2);
        var y1 = sourcePosition.Y + NodeHeight;
        var x2 = targetPosition.X + (NodeWidth / 2);
        var y2 = targetPosition.Y;

        return new GraphEdgeCurve(
            X1: x1,
            Y1: y1,
            C1X: x1,
            C1Y: y1 + 26,
            C2X: x2,
            C2Y: y2 - 26,
            X2: x2,
            Y2: y2);
    }

    private static List<QuestBoardGlobalGraphDividerModel> BuildDividerModels(
        IReadOnlyList<QuestBoardGlobalGraphLaneModel> lanes,
        int svgHeight)
    {
        var dividers = new List<QuestBoardGlobalGraphDividerModel>();
        for (var i = 0; i < lanes.Count - 1; i++)
        {
            var left = lanes[i];
            var splitX = left.LaneX + left.LaneWidth + (LaneGap / 2);
            dividers.Add(new QuestBoardGlobalGraphDividerModel(
                LeftX: splitX - 1,
                LeftTraderSlug: left.TraderSlug,
                RightX: splitX + 1,
                RightTraderSlug: lanes[i + 1].TraderSlug,
                BottomY: svgHeight));
        }

        return dividers;
    }

    private static List<QuestBoardGlobalGraphMetaModel> BuildMetadata(
        IReadOnlyDictionary<string, GraphQuest> questById,
        IReadOnlyDictionary<string, List<string>> outgoing)
    {
        var metadata = new List<QuestBoardGlobalGraphMetaModel>(questById.Count);
        foreach (var entry in questById.OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            var questId = entry.Key;
            var quest = entry.Value;
            var prerequisites = quest.PrereqIds
                .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();
            IEnumerable<string> dependentSource = outgoing.TryGetValue(questId, out var rawDependents)
                ? rawDependents
                : Array.Empty<string>();
            var dependents = dependentSource
                .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            metadata.Add(new QuestBoardGlobalGraphMetaModel(
                QuestId: questId,
                Title: quest.Title ?? "(Unknown quest)",
                StartDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax) ?? string.Empty,
                IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                Rewards: (quest.Rewards ?? Array.Empty<QuestRewardDto>())
                    .Select(reward => new QuestRewardMetaModel(reward.Type ?? string.Empty, reward.Label ?? string.Empty, reward.Amount))
                    .ToList(),
                Objectives: quest.Objectives.Select((objective, index) => new QuestObjectiveMetaModel(
                    Number: (index + 1).ToString(CultureInfo.InvariantCulture),
                    MapName: objective.MapName,
                    QuestType: objective.QuestType ?? string.Empty,
                    Description: objective.ConditionText ?? string.Empty,
                    CompletionState: objective.CompletionState ?? string.Empty)).ToList(),
                FailObjectives: quest.FailObjectives.Select(objective => new QuestObjectiveMetaModel(
                    Number: string.Empty,
                    MapName: objective.MapName,
                    QuestType: objective.QuestType ?? string.Empty,
                    Description: objective.ConditionText ?? string.Empty,
                    CompletionState: objective.CompletionState ?? string.Empty)).ToList(),
                Prerequisites: prerequisites,
                Dependents: dependents));
        }

        return metadata;
    }

    private sealed record GraphBuildData(
        IReadOnlyDictionary<string, GraphQuest> QuestById,
        IReadOnlyDictionary<string, List<string>> Outgoing,
        IReadOnlyList<string> Topo,
        IReadOnlyDictionary<string, int> Depth,
        int MaxDepth,
        IReadOnlyDictionary<int, Dictionary<string, List<GraphQuest>>> NodesByDepthByTrader);

    private sealed record GraphLayoutData(
        IReadOnlyList<QuestBoardGlobalGraphLaneModel> Lanes,
        IReadOnlyDictionary<string, (int X, int Y)> Positions,
        int SvgWidth,
        int SvgHeight);

    private sealed record GraphEdgeFlags(
        bool IsCollectorEdge,
        bool IsCollectorOwnerEdge,
        bool IsNetworkProviderEdge,
        bool IsNetworkProviderOwnerEdge,
        bool IsCrossTraderEdge);

    private sealed record GraphEdgeCurve(
        int X1,
        int Y1,
        int C1X,
        int C1Y,
        int C2X,
        int C2Y,
        int X2,
        int Y2);

    private sealed class GraphPathMetrics
    {
        private readonly IReadOnlyDictionary<string, List<string>> _outgoingSameTrader;
        private readonly Dictionary<string, int> _longestPathMemo = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _descendantCountMemo = new(StringComparer.OrdinalIgnoreCase);

        public GraphPathMetrics(IReadOnlyDictionary<string, List<string>> outgoingSameTrader)
        {
            _outgoingSameTrader = outgoingSameTrader;
        }

        public int ComputeLongestPath(string questId)
            => ComputeLongestPath(questId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        public int ComputeDescendantCount(string questId)
            => ComputeDescendantCount(questId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        private int ComputeLongestPath(string questId, HashSet<string> visiting)
        {
            if (_longestPathMemo.TryGetValue(questId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(questId))
            {
                return 0;
            }

            var best = 0;
            foreach (var childId in GetChildren(questId))
            {
                best = Math.Max(best, ComputeLongestPath(childId, visiting) + 1);
            }

            visiting.Remove(questId);
            _longestPathMemo[questId] = best;
            return best;
        }

        private int ComputeDescendantCount(string questId, HashSet<string> visiting)
        {
            if (_descendantCountMemo.TryGetValue(questId, out var cached))
            {
                return cached;
            }

            if (!visiting.Add(questId))
            {
                return 0;
            }

            var total = 0;
            foreach (var childId in GetChildren(questId))
            {
                total += 1 + ComputeDescendantCount(childId, visiting);
            }

            visiting.Remove(questId);
            _descendantCountMemo[questId] = total;
            return total;
        }

        private IEnumerable<string> GetChildren(string questId)
            => _outgoingSameTrader.TryGetValue(questId, out var children)
                ? children
                : Array.Empty<string>();
    }

    private sealed record GraphQuest(
        string QuestId,
        string Title,
        string TraderId,
        string TraderName,
        int? MinLevel,
        IReadOnlyList<string> PrereqIds,
        int? AcceptDelaySecondsMin,
        int? AcceptDelaySecondsMax,
        IReadOnlyList<QuestRewardDto> Rewards,
        IReadOnlyList<GraphObjective> Objectives,
        IReadOnlyList<GraphObjective> FailObjectives);

    private sealed record GraphObjective(
        string MapName,
        string? QuestType,
        string? ConditionText,
        string? CompletionState);
}
