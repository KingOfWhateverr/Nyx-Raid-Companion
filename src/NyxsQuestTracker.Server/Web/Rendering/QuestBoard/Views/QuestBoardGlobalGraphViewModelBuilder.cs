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
    private const int MinLaneHalfSpan = 1;

    internal QuestBoardGlobalGraphRenderModel Build(
        QuestTreeIndexResponseDto snapshot,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var traders = OrderTraders(snapshot);
        var graph = BuildGraphData(traders);
        var layout = BuildLayout(traders, graph);
        var questById = QuestBoardViewModelShared.BuildQuestById(traders.SelectMany(t => t.Quests));
        var dependentsByQuestId = QuestBoardViewModelShared.BuildDependentsByQuestId(questById);
        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var details = BuildDetails(graph.Topo, questById, graph.QuestById, dependentsByQuestId, labels, isSpecialItemTpl, globalLocaleValue);

        return new QuestBoardGlobalGraphRenderModel(
            SectionLabels: labels,
            Lanes: layout.Lanes,
            Dividers: BuildDividerModels(layout.Lanes, layout.SvgHeight),
            Edges: BuildEdgeModels(graph, layout.Positions),
            Nodes: BuildNodeModels(graph, layout.Positions, globalLocaleValue),
            Details: details,
            InitialPaneKey: details.FirstOrDefault()?.PaneKey,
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
        var sameTraderOutgoing = BuildSameTraderOutgoingEdges(questById);
        var sameTraderIncoming = BuildSameTraderIncomingEdges(questById);
        var metrics = new GraphPathMetrics(sameTraderOutgoing);
        var placementData = BuildPlacementPlans(traders, questById, sameTraderIncoming, sameTraderOutgoing, metrics, depth);
        var depthBuckets = BuildDepthBuckets(questById.Values, depth, placementData.PlacementsByQuestId, metrics);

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


    private static GraphPlacementData BuildPlacementPlans(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, GraphQuest> questById,
        IReadOnlyDictionary<string, List<string>> sameTraderIncoming,
        IReadOnlyDictionary<string, List<string>> sameTraderOutgoing,
        GraphPathMetrics metrics,
        IReadOnlyDictionary<string, int> depth)
    {
        var placementsByQuestId = new Dictionary<string, GraphNodePlacementPlan>(StringComparer.OrdinalIgnoreCase);
        var maxAbsRailByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var trader in traders)
        {
            var traderQuestIds = questById.Values
                .Where(q => string.Equals(q.TraderId, trader.TraderId, StringComparison.OrdinalIgnoreCase))
                .Select(q => q.QuestId)
                .ToList();

            if (traderQuestIds.Count == 0)
            {
                maxAbsRailByTrader[trader.TraderId] = MinLaneHalfSpan;
                continue;
            }

            var orderedQuestIds = OrderQuestIdsByGraphScore(traderQuestIds, questById, metrics, depth);
            var roots = traderQuestIds
                .Where(questId => !sameTraderIncoming[questId].Any())
                .ToList();
            var orderedRoots = OrderQuestIdsByGraphScore(roots, questById, metrics, depth);
            var backboneRootQuestId = orderedRoots.FirstOrDefault() ?? orderedQuestIds[0];
            var backbonePath = BuildBackbonePath(backboneRootQuestId, sameTraderOutgoing, questById, metrics, depth);
            var backboneIndex = backbonePath
                .Select((questId, index) => new KeyValuePair<string, int>(questId, index))
                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value, StringComparer.OrdinalIgnoreCase);

            var primaryParentByQuestId = BuildPrimaryParentLookup(
                traderQuestIds,
                sameTraderIncoming,
                questById,
                metrics,
                depth,
                backbonePath,
                backboneIndex);
            var primaryChildrenByQuestId = traderQuestIds.ToDictionary(id => id, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in primaryParentByQuestId)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Value))
                {
                    primaryChildrenByQuestId[kvp.Value!].Add(kvp.Key);
                }
            }

            foreach (var questId in primaryChildrenByQuestId.Keys.ToList())
            {
                primaryChildrenByQuestId[questId] = OrderQuestIdsByGraphScore(primaryChildrenByQuestId[questId], questById, metrics, depth);
            }

            var maxAbsRail = 0;
            for (var index = 0; index < backbonePath.Count; index++)
            {
                var questId = backbonePath[index];
                placementsByQuestId[questId] = new GraphNodePlacementPlan(
                    Rail: 0,
                    Role: GraphNodeRole.Backbone,
                    BackboneOrder: index,
                    PrimaryParentQuestId: index > 0 ? backbonePath[index - 1] : null);
            }

            var familySpecs = new List<GraphFamilySpec>();
            var rootOrder = 0;

            for (var index = 0; index < backbonePath.Count; index++)
            {
                var questId = backbonePath[index];
                var nextBackboneQuestId = index + 1 < backbonePath.Count ? backbonePath[index + 1] : null;
                var branchChildren = primaryChildrenByQuestId[questId]
                    .Where(childQuestId => !string.Equals(childQuestId, nextBackboneQuestId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var preferredSides = BuildAlternatingSides(branchChildren.Count);
                for (var branchIndex = 0; branchIndex < branchChildren.Count; branchIndex++)
                {
                    familySpecs.Add(new GraphFamilySpec(
                        RootQuestId: branchChildren[branchIndex],
                        RootRole: GraphNodeRole.Branch,
                        PreferredSide: preferredSides[branchIndex],
                        PrimaryParentQuestId: questId,
                        RootOrder: rootOrder++));
                }
            }

            var chapterRoots = orderedRoots
                .Where(questId => !string.Equals(questId, backboneRootQuestId, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var chapterSides = BuildAlternatingSides(chapterRoots.Count);
            for (var chapterIndex = 0; chapterIndex < chapterRoots.Count; chapterIndex++)
            {
                familySpecs.Add(new GraphFamilySpec(
                    RootQuestId: chapterRoots[chapterIndex],
                    RootRole: GraphNodeRole.ChapterRoot,
                    PreferredSide: chapterSides[chapterIndex],
                    PrimaryParentQuestId: null,
                    RootOrder: rootOrder++));
            }

            var familyBlocks = familySpecs
                .Select(spec => BuildFamilyBlock(spec, primaryChildrenByQuestId, metrics, depth))
                .ToList();

            var coveredQuestIds = new HashSet<string>(backbonePath, StringComparer.OrdinalIgnoreCase);
            foreach (var block in familyBlocks)
            {
                foreach (var memberQuestId in block.LocalRailOffsetByQuestId.Keys)
                {
                    coveredQuestIds.Add(memberQuestId);
                }
            }

            var detachedRoots = orderedQuestIds
                .Where(questId => !coveredQuestIds.Contains(questId))
                .ToList();
            var detachedSides = BuildAlternatingSides(detachedRoots.Count);
            for (var detachedIndex = 0; detachedIndex < detachedRoots.Count; detachedIndex++)
            {
                familyBlocks.Add(BuildFamilyBlock(
                    new GraphFamilySpec(
                        RootQuestId: detachedRoots[detachedIndex],
                        RootRole: GraphNodeRole.DetachedRoot,
                        PreferredSide: detachedSides[detachedIndex],
                        PrimaryParentQuestId: null,
                        RootOrder: rootOrder++),
                    primaryChildrenByQuestId,
                    metrics,
                    depth));
            }

            var baseRailByFamilyRoot = PackFamilyBlocks(familyBlocks);

            foreach (var block in familyBlocks)
            {
                if (!baseRailByFamilyRoot.TryGetValue(block.RootQuestId, out var baseRail))
                {
                    baseRail = 1;
                }

                ApplyFamilyBlockPlacements(block, baseRail, placementsByQuestId, ref maxAbsRail);
            }

            maxAbsRailByTrader[trader.TraderId] = Math.Max(MinLaneHalfSpan, maxAbsRail);
        }

        return new GraphPlacementData(
            PlacementsByQuestId: placementsByQuestId,
            MaxAbsRailByTrader: maxAbsRailByTrader);
    }


    private static Dictionary<string, string?> BuildPrimaryParentLookup(
        IReadOnlyList<string> traderQuestIds,
        IReadOnlyDictionary<string, List<string>> sameTraderIncoming,
        IReadOnlyDictionary<string, GraphQuest> questById,
        GraphPathMetrics metrics,
        IReadOnlyDictionary<string, int> depth,
        IReadOnlyList<string> backbonePath,
        IReadOnlyDictionary<string, int> backboneIndex)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var questId in OrderQuestIdsByGraphScore(traderQuestIds, questById, metrics, depth))
        {
            if (backboneIndex.TryGetValue(questId, out var indexOnBackbone) && indexOnBackbone > 0)
            {
                result[questId] = backbonePath[indexOnBackbone - 1];
                continue;
            }

            var parents = sameTraderIncoming[questId];
            if (parents.Count == 0)
            {
                result[questId] = null;
                continue;
            }

            result[questId] = parents
                .OrderByDescending(parentQuestId => backboneIndex.ContainsKey(parentQuestId))
                .ThenByDescending(parentQuestId => backboneIndex.TryGetValue(parentQuestId, out var backboneParentIndex) ? backboneParentIndex : -1)
                .ThenByDescending(parentQuestId => depth.TryGetValue(parentQuestId, out var parentDepth) ? parentDepth : 0)
                .ThenByDescending(parentQuestId => metrics.ComputeLongestPath(parentQuestId))
                .ThenByDescending(parentQuestId => metrics.ComputeDescendantCount(parentQuestId))
                .ThenBy(parentQuestId => questById[parentQuestId].MinLevel ?? int.MaxValue)
                .ThenBy(parentQuestId => questById[parentQuestId].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(parentQuestId => parentQuestId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        return result;
    }

    private static List<string> BuildBackbonePath(
        string backboneRootQuestId,
        IReadOnlyDictionary<string, List<string>> sameTraderOutgoing,
        IReadOnlyDictionary<string, GraphQuest> questById,
        GraphPathMetrics metrics,
        IReadOnlyDictionary<string, int> depth)
    {
        var path = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentQuestId = backboneRootQuestId;

        while (!string.IsNullOrWhiteSpace(currentQuestId) && visited.Add(currentQuestId))
        {
            path.Add(currentQuestId);
            if (!sameTraderOutgoing.TryGetValue(currentQuestId, out var children) || children.Count == 0)
            {
                break;
            }

            var nextQuestId = OrderQuestIdsByGraphScore(
                children.Where(childQuestId => !visited.Contains(childQuestId)),
                questById,
                metrics,
                depth)
                .FirstOrDefault();
            if (string.IsNullOrWhiteSpace(nextQuestId))
            {
                break;
            }

            currentQuestId = nextQuestId;
        }

        return path;
    }

    private static GraphFamilyBlock BuildFamilyBlock(
        GraphFamilySpec spec,
        IReadOnlyDictionary<string, List<string>> primaryChildrenByQuestId,
        GraphPathMetrics metrics,
        IReadOnlyDictionary<string, int> depth)
    {
        var localRailOffsetByQuestId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var roleByQuestId = new Dictionary<string, GraphNodeRole>(StringComparer.OrdinalIgnoreCase);
        var primaryParentByQuestId = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        AssignFamilyLocalOffsets(
            spec.RootQuestId,
            0,
            spec.RootRole,
            spec.PrimaryParentQuestId,
            primaryChildrenByQuestId,
            localRailOffsetByQuestId,
            roleByQuestId,
            primaryParentByQuestId,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        var memberQuestIds = localRailOffsetByQuestId.Keys.ToList();
        var minDepth = memberQuestIds.Count == 0
            ? 0
            : memberQuestIds.Min(questId => depth.TryGetValue(questId, out var memberDepth) ? memberDepth : 0);
        var maxDepth = memberQuestIds.Count == 0
            ? 0
            : memberQuestIds.Max(questId => depth.TryGetValue(questId, out var memberDepth) ? memberDepth : 0);
        var width = localRailOffsetByQuestId.Count == 0 ? 1 : localRailOffsetByQuestId.Values.Max() + 1;

        return new GraphFamilyBlock(
            RootQuestId: spec.RootQuestId,
            RootRole: spec.RootRole,
            PreferredSide: spec.PreferredSide,
            PrimaryParentQuestId: spec.PrimaryParentQuestId,
            RootOrder: spec.RootOrder,
            MinDepth: minDepth,
            MaxDepth: maxDepth,
            Width: width,
            LongestPath: metrics.ComputeLongestPath(spec.RootQuestId),
            DescendantCount: metrics.ComputeDescendantCount(spec.RootQuestId),
            LocalRailOffsetByQuestId: localRailOffsetByQuestId,
            RoleByQuestId: roleByQuestId,
            PrimaryParentByQuestId: primaryParentByQuestId);
    }

    private static void AssignFamilyLocalOffsets(
        string questId,
        int localRailOffset,
        GraphNodeRole currentRole,
        string? primaryParentQuestId,
        IReadOnlyDictionary<string, List<string>> primaryChildrenByQuestId,
        IDictionary<string, int> localRailOffsetByQuestId,
        IDictionary<string, GraphNodeRole> roleByQuestId,
        IDictionary<string, string?> primaryParentByQuestId,
        ISet<string> visited)
    {
        if (!visited.Add(questId))
        {
            return;
        }

        localRailOffsetByQuestId[questId] = localRailOffset;
        roleByQuestId[questId] = currentRole;
        primaryParentByQuestId[questId] = primaryParentQuestId;

        if (!primaryChildrenByQuestId.TryGetValue(questId, out var children) || children.Count == 0)
        {
            return;
        }

        AssignFamilyLocalOffsets(
            children[0],
            localRailOffset,
            GraphNodeRole.Branch,
            questId,
            primaryChildrenByQuestId,
            localRailOffsetByQuestId,
            roleByQuestId,
            primaryParentByQuestId,
            visited);

        if (children.Count == 1)
        {
            return;
        }

        var outwardRailOffset = localRailOffset + 1;
        for (var index = 1; index < children.Count; index++)
        {
            AssignFamilyLocalOffsets(
                children[index],
                outwardRailOffset,
                GraphNodeRole.Branch,
                questId,
                primaryChildrenByQuestId,
                localRailOffsetByQuestId,
                roleByQuestId,
                primaryParentByQuestId,
                visited);
        }
    }

    private static Dictionary<string, int> PackFamilyBlocks(IReadOnlyList<GraphFamilyBlock> familyBlocks)
    {
        var baseRailByFamilyRoot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        PackFamilyBlocksForSide(
            familyBlocks.Where(block => block.PreferredSide < 0).ToList(),
            baseRailByFamilyRoot);
        PackFamilyBlocksForSide(
            familyBlocks.Where(block => block.PreferredSide > 0).ToList(),
            baseRailByFamilyRoot);

        return baseRailByFamilyRoot;
    }

    private static void PackFamilyBlocksForSide(
        IReadOnlyList<GraphFamilyBlock> familyBlocks,
        IDictionary<string, int> baseRailByFamilyRoot)
    {
        var activeBlocks = new List<GraphPackedBlockState>();
        foreach (var block in familyBlocks
                     .OrderBy(block => block.MinDepth)
                     .ThenBy(block => GetPackedRoleOrder(block.RootRole))
                     .ThenByDescending(block => block.Width)
                     .ThenByDescending(block => block.LongestPath)
                     .ThenByDescending(block => block.DescendantCount)
                     .ThenBy(block => block.RootOrder))
        {
            activeBlocks.RemoveAll(active => active.MaxDepth < block.MinDepth);

            var baseRail = 1;
            while (true)
            {
                var nextBaseRail = FindNextCollidingBaseRail(baseRail, block.Width, activeBlocks);
                if (nextBaseRail == baseRail)
                {
                    break;
                }

                baseRail = nextBaseRail;
            }

            baseRailByFamilyRoot[block.RootQuestId] = baseRail;
            activeBlocks.Add(new GraphPackedBlockState(
                MaxDepth: block.MaxDepth,
                BaseRail: baseRail,
                Width: block.Width));
        }
    }

    private static int FindNextCollidingBaseRail(
        int baseRail,
        int width,
        IReadOnlyList<GraphPackedBlockState> activeBlocks)
    {
        var proposedEnd = baseRail + width - 1;
        foreach (var activeBlock in activeBlocks.OrderBy(active => active.BaseRail))
        {
            var activeEnd = activeBlock.BaseRail + activeBlock.Width - 1;
            if (proposedEnd < activeBlock.BaseRail || baseRail > activeEnd)
            {
                continue;
            }

            return activeEnd + 1;
        }

        return baseRail;
    }

    private static int GetPackedRoleOrder(GraphNodeRole role)
        => role switch
        {
            GraphNodeRole.Branch => 0,
            GraphNodeRole.ChapterRoot => 1,
            GraphNodeRole.DetachedRoot => 2,
            _ => 3,
        };

    private static void ApplyFamilyBlockPlacements(
        GraphFamilyBlock block,
        int baseRail,
        IDictionary<string, GraphNodePlacementPlan> placementsByQuestId,
        ref int maxAbsRail)
    {
        foreach (var questId in block.LocalRailOffsetByQuestId.Keys)
        {
            var localRailOffset = block.LocalRailOffsetByQuestId[questId];
            var railMagnitude = baseRail + localRailOffset;
            var rail = block.PreferredSide < 0 ? -railMagnitude : railMagnitude;
            var role = block.RoleByQuestId.TryGetValue(questId, out var configuredRole)
                ? configuredRole
                : GraphNodeRole.Branch;
            var primaryParentQuestId = block.PrimaryParentByQuestId.TryGetValue(questId, out var configuredPrimaryParentQuestId)
                ? configuredPrimaryParentQuestId
                : block.PrimaryParentQuestId;

            placementsByQuestId[questId] = new GraphNodePlacementPlan(
                Rail: rail,
                Role: role,
                BackboneOrder: -1,
                PrimaryParentQuestId: primaryParentQuestId);
            maxAbsRail = Math.Max(maxAbsRail, Math.Abs(rail));
        }
    }

    private static List<int> BuildAlternatingSides(int count)
    {
        var sides = new List<int>(count);
        for (var index = 0; index < count; index++)
        {
            sides.Add(index % 2 == 0 ? -1 : 1);
        }

        return sides;
    }

    private static List<string> OrderQuestIdsByGraphScore(
        IEnumerable<string> questIds,
        IReadOnlyDictionary<string, GraphQuest> questById,
        GraphPathMetrics metrics,
        IReadOnlyDictionary<string, int> depth)
        => questIds
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(questId => metrics.ComputeLongestPath(questId))
            .ThenByDescending(questId => metrics.ComputeDescendantCount(questId))
            .ThenBy(questId => depth.TryGetValue(questId, out var questDepth) ? questDepth : int.MaxValue)
            .ThenBy(questId => questById[questId].MinLevel ?? int.MaxValue)
            .ThenBy(questId => questById[questId].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(questId => questId, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static IReadOnlyDictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>> BuildDepthBuckets(
        IEnumerable<GraphQuest> quests,
        IReadOnlyDictionary<string, int> depth,
        IReadOnlyDictionary<string, GraphNodePlacementPlan> placementsByQuestId,
        GraphPathMetrics metrics)
    {
        var result = new Dictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>>();

        foreach (var quest in quests)
        {
            if (!depth.TryGetValue(quest.QuestId, out var questDepth)
                || !placementsByQuestId.TryGetValue(quest.QuestId, out var placement))
            {
                continue;
            }

            if (!result.TryGetValue(questDepth, out var traderBuckets))
            {
                traderBuckets = new Dictionary<string, Dictionary<int, List<GraphQuest>>>(StringComparer.OrdinalIgnoreCase);
                result[questDepth] = traderBuckets;
            }

            if (!traderBuckets.TryGetValue(quest.TraderId, out var railBuckets))
            {
                railBuckets = new Dictionary<int, List<GraphQuest>>();
                traderBuckets[quest.TraderId] = railBuckets;
            }

            if (!railBuckets.TryGetValue(placement.Rail, out var railBucket))
            {
                railBucket = new List<GraphQuest>();
                railBuckets[placement.Rail] = railBucket;
            }

            railBucket.Add(quest);
        }

        foreach (var depthEntry in result.Values)
        {
            foreach (var traderEntry in depthEntry.Values)
            {
                foreach (var rail in traderEntry.Keys.ToList())
                {
                    traderEntry[rail] = traderEntry[rail]
                        .OrderBy(quest => GetNodeRoleOrder(placementsByQuestId[quest.QuestId].Role))
                        .ThenBy(quest => placementsByQuestId[quest.QuestId].BackboneOrder < 0 ? int.MaxValue : placementsByQuestId[quest.QuestId].BackboneOrder)
                        .ThenByDescending(quest => metrics.ComputeLongestPath(quest.QuestId))
                        .ThenByDescending(quest => metrics.ComputeDescendantCount(quest.QuestId))
                        .ThenBy(quest => quest.MinLevel ?? int.MaxValue)
                        .ThenBy(quest => quest.Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(quest => quest.QuestId, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }
        }

        return result;
    }

    private static int GetNodeRoleOrder(GraphNodeRole role)
        => role switch
        {
            GraphNodeRole.Backbone => 0,
            GraphNodeRole.ChapterRoot => 1,
            GraphNodeRole.Branch => 2,
            _ => 3,
        };

    private static GraphLayoutData BuildLayout(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph)
    {
        var laneHalfSpanByTrader = graph.MaxAbsRailByTrader;
        var laneXByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lanes = BuildLaneModels(traders, laneHalfSpanByTrader, laneXByTrader);
        var positions = BuildPositions(
            traders,
            graph,
            laneHalfSpanByTrader,
            laneXByTrader);

        return new GraphLayoutData(
            Lanes: lanes,
            Positions: positions,
            SvgWidth: ComputeSvgWidth(lanes),
            SvgHeight: ComputeSvgHeight(positions));
    }

    private static int ComputeSvgWidth(IReadOnlyList<QuestBoardGlobalGraphLaneModel> lanes)
        => lanes.Count == 0
            ? MarginX * 2
            : lanes[^1].LaneX + lanes[^1].LaneWidth + MarginX;

    private static int ComputeSvgHeight(IReadOnlyDictionary<string, (int X, int Y)> positions)
        => positions.Count == 0
            ? 86
            : positions.Values.Max(position => position.Y + NodeHeight) + 26;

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
                    quest.AcceptDelaySecondsMax);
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

    private static Dictionary<string, Dictionary<int, int>> ComputeDepthTopByTrader(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph)
    {
        var result = new Dictionary<string, Dictionary<int, int>>(StringComparer.OrdinalIgnoreCase);

        foreach (var trader in traders)
        {
            var depthEntries = new List<GraphTraderDepthBand>();
            for (var depth = 0; depth <= graph.MaxDepth; depth++)
            {
                if (!graph.DepthBuckets.TryGetValue(depth, out var traderBucketsAtDepth)
                    || !traderBucketsAtDepth.TryGetValue(trader.TraderId, out var railBuckets)
                    || railBuckets.Count == 0)
                {
                    continue;
                }

                depthEntries.Add(BuildTraderDepthBand(depth, railBuckets, graph));
            }

            if (depthEntries.Count == 0)
            {
                result[trader.TraderId] = new Dictionary<int, int>();
                continue;
            }

            var topByDepth = new Dictionary<int, int>();
            var currentTop = 60;
            GraphTraderDepthBand? previousBand = null;
            var previousBottom = 0;

            foreach (var band in depthEntries)
            {
                if (previousBand is not null)
                {
                    currentTop = previousBottom + ComputeVerticalGap(previousBand, band);
                }

                topByDepth[band.Depth] = currentTop;
                previousBottom = currentTop + ComputeBandContentHeight(band.RowCount);
                previousBand = band;
            }

            result[trader.TraderId] = topByDepth;
        }

        return result;
    }

    private static GraphTraderDepthBand BuildTraderDepthBand(
        int depth,
        IReadOnlyDictionary<int, List<GraphQuest>> railBuckets,
        GraphBuildData graph)
    {
        var rowCount = railBuckets.Count == 0 ? 1 : railBuckets.Values.Max(bucket => bucket.Count);
        var questIds = railBuckets.Values
            .SelectMany(bucket => bucket)
            .Select(quest => quest.QuestId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var linearNodeCount = questIds.Count(questId => IsLinearQuestForVerticalCompaction(questId, graph));
        var hasBackboneNode = questIds.Any(questId => graph.PlacementsByQuestId.TryGetValue(questId, out var placement) && placement.Role == GraphNodeRole.Backbone);
        var hasDetachedNode = questIds.Any(questId => graph.PlacementsByQuestId.TryGetValue(questId, out var placement) && placement.Role == GraphNodeRole.DetachedRoot);

        return new GraphTraderDepthBand(
            Depth: depth,
            RowCount: rowCount,
            NodeCount: questIds.Count,
            LinearNodeCount: linearNodeCount,
            HasBackboneNode: hasBackboneNode,
            HasDetachedNode: hasDetachedNode);
    }

    private static bool IsLinearQuestForVerticalCompaction(string questId, GraphBuildData graph)
    {
        if (!graph.QuestById.ContainsKey(questId))
        {
            return false;
        }

        var incomingCount = graph.SameTraderIncoming.TryGetValue(questId, out var incoming) ? incoming.Count : 0;
        var outgoingCount = graph.SameTraderOutgoing.TryGetValue(questId, out var outgoing) ? outgoing.Count : 0;
        if (incomingCount > 1 || outgoingCount > 1)
        {
            return false;
        }

        if (!graph.PlacementsByQuestId.TryGetValue(questId, out var placement))
        {
            return false;
        }

        return placement.Role != GraphNodeRole.DetachedRoot;
    }

    private static int ComputeVerticalGap(GraphTraderDepthBand previousBand, GraphTraderDepthBand currentBand)
    {
        if (previousBand.IsPureLinear && currentBand.IsPureLinear)
        {
            return 6;
        }

        if (previousBand.IsCompact && currentBand.IsCompact)
        {
            return 10;
        }

        if (previousBand.RowCount == 1 && currentBand.RowCount == 1)
        {
            return 12;
        }

        if (previousBand.RowCount <= 2 && currentBand.RowCount <= 2)
        {
            return 16;
        }

        return 22;
    }

    private static int ComputeBandContentHeight(int rowCount)
        => NodeHeight + Math.Max(0, rowCount - 1) * RowHeight;

    private static List<QuestBoardGlobalGraphLaneModel> BuildLaneModels(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, int> laneHalfSpanByTrader,
        IDictionary<string, int> laneXByTrader)
    {
        var lanes = new List<QuestBoardGlobalGraphLaneModel>(traders.Count);
        var xCursor = MarginX;

        foreach (var trader in traders)
        {
            var halfSpan = laneHalfSpanByTrader.TryGetValue(trader.TraderId, out var configuredHalfSpan)
                ? configuredHalfSpan
                : MinLaneHalfSpan;
            var laneColumns = (halfSpan * 2) + 1;
            var laneWidth = (laneColumns * NodeWidth) + ((laneColumns - 1) * ColumnGap);
            var headerX = xCursor + (laneWidth / 2);
            var centerRailX = xCursor + (halfSpan * (NodeWidth + ColumnGap)) + (NodeWidth / 2);

            laneXByTrader[trader.TraderId] = xCursor;
            lanes.Add(new QuestBoardGlobalGraphLaneModel(
                TraderId: trader.TraderId,
                Label: string.IsNullOrWhiteSpace(trader.Name) ? "(Unknown trader)" : trader.Name!,
                HeaderX: headerX,
                LaneX: xCursor,
                LaneWidth: laneWidth,
                CenterRailX: centerRailX,
                TraderSlug: QuestBoardViewModelShared.TraderCssSlug(trader.Name)));
            xCursor += laneWidth + LaneGap;
        }

        return lanes;
    }

    private static Dictionary<string, (int X, int Y)> BuildPositions(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph,
        IReadOnlyDictionary<string, int> laneHalfSpanByTrader,
        IReadOnlyDictionary<string, int> laneXByTrader)
    {
        var positions = new Dictionary<string, (int X, int Y)>(StringComparer.OrdinalIgnoreCase);
        var depthTopByTrader = ComputeDepthTopByTrader(traders, graph);

        foreach (var trader in traders)
        {
            var laneX = laneXByTrader[trader.TraderId];
            var laneHalfSpan = laneHalfSpanByTrader.TryGetValue(trader.TraderId, out var configuredHalfSpan)
                ? configuredHalfSpan
                : MinLaneHalfSpan;
            var topByDepth = depthTopByTrader.TryGetValue(trader.TraderId, out var configuredTopByDepth)
                ? configuredTopByDepth
                : null;

            for (var depth = 0; depth <= graph.MaxDepth; depth++)
            {
                if (!graph.DepthBuckets.TryGetValue(depth, out var traderBucketsAtDepth)
                    || !traderBucketsAtDepth.TryGetValue(trader.TraderId, out var railBuckets))
                {
                    continue;
                }

                var bandTop = topByDepth is not null && topByDepth.TryGetValue(depth, out var configuredBandTop)
                    ? configuredBandTop
                    : 60;

                foreach (var railEntry in railBuckets.OrderBy(kvp => kvp.Key))
                {
                    var columnIndex = railEntry.Key + laneHalfSpan;
                    var x = laneX + (columnIndex * (NodeWidth + ColumnGap));

                    for (var row = 0; row < railEntry.Value.Count; row++)
                    {
                        positions[railEntry.Value[row].QuestId] = (
                            x,
                            bandTop + (row * RowHeight));
                    }
                }
            }
        }

        return positions;
    }

    private static List<QuestBoardGlobalGraphNodeModel> BuildNodeModels(
        GraphBuildData graph,
        IReadOnlyDictionary<string, (int X, int Y)> positions,
        Func<string, string?> globalLocaleValue)
    {
        var nodes = new List<QuestBoardGlobalGraphNodeModel>(graph.Topo.Count);
        foreach (var questId in graph.Topo)
        {
            if (!positions.TryGetValue(questId, out var position)
                || !graph.QuestById.TryGetValue(questId, out var quest)
                || !graph.PlacementsByQuestId.TryGetValue(questId, out var placement))
            {
                continue;
            }

            nodes.Add(new QuestBoardGlobalGraphNodeModel(
                PaneKey: quest.QuestId,
                QuestId: quest.QuestId,
                StatusQuestIds: new[] { quest.QuestId },
                Title: QuestBoardViewModelShared.Trunc(
                    QuestBoardViewModelShared.ResolveQuestDisplayName(quest.QuestId, quest.Title, globalLocaleValue),
                    46),
                Meta: quest.MinLevel.HasValue
                    ? $"Lv {quest.MinLevel.Value.ToString(CultureInfo.InvariantCulture)}+"
                    : "Lv ?",
                IsCollector: string.Equals(quest.QuestId, CollectorQuestId, StringComparison.OrdinalIgnoreCase),
                IsEventQuest: QuestBoardRenderHelpers.IsEventQuest(quest.QuestId),
                IsBackbone: placement.Role == GraphNodeRole.Backbone,
                IsChapterRoot: placement.Role == GraphNodeRole.ChapterRoot,
                IsDetachedRoot: placement.Role == GraphNodeRole.DetachedRoot,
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
        GraphBuildData graph,
        IReadOnlyDictionary<string, (int X, int Y)> positions)
    {
        var edges = new List<QuestBoardGlobalGraphEdgeModel>();
        foreach (var prerequisite in graph.Outgoing)
        {
            if (!positions.TryGetValue(prerequisite.Key, out var sourcePosition)
                || !graph.QuestById.TryGetValue(prerequisite.Key, out var sourceQuest)
                || !graph.PlacementsByQuestId.TryGetValue(prerequisite.Key, out var sourcePlacement))
            {
                continue;
            }

            foreach (var targetQuestId in prerequisite.Value)
            {
                if (!positions.TryGetValue(targetQuestId, out var targetPosition)
                    || !graph.QuestById.TryGetValue(targetQuestId, out var targetQuest)
                    || !graph.PlacementsByQuestId.TryGetValue(targetQuestId, out var targetPlacement))
                {
                    continue;
                }

                var edgeFlags = BuildEdgeFlags(prerequisite.Key, targetQuestId, sourceQuest, targetQuest, sourcePlacement, targetPlacement);
                var pathData = BuildEdgePathData(sourcePosition, targetPosition, sourcePlacement, targetPlacement, edgeFlags);

                edges.Add(new QuestBoardGlobalGraphEdgeModel(
                    SourceQuestId: prerequisite.Key,
                    TargetQuestId: targetQuestId,
                    TraderSlug: QuestBoardViewModelShared.TraderCssSlug(sourceQuest.TraderName),
                    IsCollectorEdge: edgeFlags.IsCollectorEdge,
                    IsCollectorOwnerEdge: edgeFlags.IsCollectorOwnerEdge,
                    IsNetworkProviderEdge: edgeFlags.IsNetworkProviderEdge,
                    IsNetworkProviderOwnerEdge: edgeFlags.IsNetworkProviderOwnerEdge,
                    IsCrossTraderEdge: edgeFlags.IsCrossTraderEdge,
                    IsPrimaryEdge: edgeFlags.IsPrimaryEdge,
                    IsBackboneEdge: edgeFlags.IsBackboneEdge,
                    IsSecondarySameTraderEdge: edgeFlags.IsSecondarySameTraderEdge,
                    PathData: pathData));
            }
        }

        return edges;
    }

    private static GraphEdgeFlags BuildEdgeFlags(
        string sourceQuestId,
        string targetQuestId,
        GraphQuest sourceQuest,
        GraphQuest targetQuest,
        GraphNodePlacementPlan sourcePlacement,
        GraphNodePlacementPlan targetPlacement)
    {
        var isCollectorEdge = IsSpecialQuestEdge(sourceQuestId, targetQuestId, CollectorQuestId);
        var isNetworkProviderEdge = IsSpecialQuestEdge(sourceQuestId, targetQuestId, NetworkProviderPart1QuestId);
        var isCrossTraderEdge = !string.Equals(sourceQuest.TraderId, targetQuest.TraderId, StringComparison.OrdinalIgnoreCase);
        var isPrimaryEdge = !isCrossTraderEdge
            && string.Equals(targetPlacement.PrimaryParentQuestId, sourceQuestId, StringComparison.OrdinalIgnoreCase);
        var isBackboneEdge = isPrimaryEdge
            && sourcePlacement.Role == GraphNodeRole.Backbone
            && targetPlacement.Role == GraphNodeRole.Backbone
            && targetPlacement.BackboneOrder == sourcePlacement.BackboneOrder + 1;

        return new GraphEdgeFlags(
            IsCollectorEdge: isCollectorEdge,
            IsCollectorOwnerEdge: isCollectorEdge && IsOwnerEdge(targetQuestId, CollectorQuestId, sourceQuest, targetQuest, "Fence"),
            IsNetworkProviderEdge: isNetworkProviderEdge,
            IsNetworkProviderOwnerEdge: isNetworkProviderEdge && IsOwnerEdge(targetQuestId, NetworkProviderPart1QuestId, sourceQuest, targetQuest, "Mechanic"),
            IsCrossTraderEdge: isCrossTraderEdge,
            IsPrimaryEdge: isPrimaryEdge,
            IsBackboneEdge: isBackboneEdge,
            IsSecondarySameTraderEdge: !isCrossTraderEdge && !isPrimaryEdge);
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

    private static string BuildEdgePathData(
        (int X, int Y) sourcePosition,
        (int X, int Y) targetPosition,
        GraphNodePlacementPlan sourcePlacement,
        GraphNodePlacementPlan targetPlacement,
        GraphEdgeFlags edgeFlags)
    {
        var sourceCenterX = sourcePosition.X + (NodeWidth / 2);
        var sourceLeftX = sourcePosition.X;
        var sourceRightX = sourcePosition.X + NodeWidth;
        var sourceTopY = sourcePosition.Y;
        var sourceMidY = sourcePosition.Y + (NodeHeight / 2);
        var sourceBottomY = sourcePosition.Y + NodeHeight;

        var targetCenterX = targetPosition.X + (NodeWidth / 2);
        var targetLeftX = targetPosition.X;
        var targetRightX = targetPosition.X + NodeWidth;
        var targetTopY = targetPosition.Y;
        var targetMidY = targetPosition.Y + (NodeHeight / 2);

        if (edgeFlags.IsBackboneEdge || (edgeFlags.IsPrimaryEdge && sourcePlacement.Rail == targetPlacement.Rail))
        {
            return FormattableString.Invariant($"M {sourceCenterX} {sourceBottomY} C {sourceCenterX} {sourceBottomY + 26}, {targetCenterX} {targetTopY - 26}, {targetCenterX} {targetTopY}");
        }

        if (edgeFlags.IsPrimaryEdge || edgeFlags.IsSecondarySameTraderEdge)
        {
            var isRightward = targetPlacement.Rail > sourcePlacement.Rail;
            var x1 = isRightward ? sourceRightX : sourceLeftX;
            var x2 = isRightward ? targetLeftX : targetRightX;
            var deltaX = Math.Abs(x2 - x1);
            var controlOffset = Math.Max(56, deltaX / 2);
            var c1X = isRightward ? x1 + controlOffset : x1 - controlOffset;
            var c2X = isRightward ? x2 - controlOffset : x2 + controlOffset;

            return FormattableString.Invariant($"M {x1} {sourceMidY} C {c1X} {sourceMidY}, {c2X} {targetMidY}, {x2} {targetMidY}");
        }

        var overlayOffset = Math.Max(72, Math.Abs(targetCenterX - sourceCenterX) / 3);
        var sourceControlX = sourceCenterX < targetCenterX ? sourceCenterX + overlayOffset : sourceCenterX - overlayOffset;
        var targetControlX = sourceCenterX < targetCenterX ? targetCenterX - overlayOffset : targetCenterX + overlayOffset;
        return FormattableString.Invariant($"M {sourceCenterX} {sourceBottomY} C {sourceControlX} {sourceBottomY + 38}, {targetControlX} {targetTopY - 38}, {targetCenterX} {targetTopY}");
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

    private static List<QuestBoardQuestDetailModel> BuildDetails(
        IReadOnlyList<string> topo,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, GraphQuest> graphQuestById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        QuestPaneSectionLabelsModel labels,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string?> globalLocaleValue)
    {
        var details = new List<QuestBoardQuestDetailModel>(topo.Count);
        foreach (var questId in topo)
        {
            if (!questById.TryGetValue(questId, out var quest)
                || !graphQuestById.TryGetValue(questId, out var graphQuest))
            {
                continue;
            }

            var objectives = BuildDetailObjectiveLines(quest.Objectives);
            var dependentUnlockRewards = QuestBoardViewModelShared.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);
            details.Add(QuestBoardViewModelShared.BuildQuestDetail(
                paneKey: questId,
                questId: questId,
                title: QuestBoardViewModelShared.ResolveQuestDisplayName(questId, quest.Title, globalLocaleValue),
                traderName: graphQuest.TraderName,
                minLevel: quest.MinLevel,
                isEventQuest: QuestBoardRenderHelpers.IsEventQuest(questId),
                startDelay: QuestBoardRenderHelpers.FormatStartDelay(quest.AcceptDelaySecondsMin, quest.AcceptDelaySecondsMax),
                prerequisiteLabels: QuestBoardViewModelShared.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue),
                failConditions: QuestBoardViewModelShared.BuildFailConditionInfo(QuestBoardViewModelShared.FlattenObjectives(quest.FailConditions), globalLocaleValue),
                startingItems: QuestBoardViewModelShared.BuildRewardDisplayModels(quest.StartingItems, isSpecialItemTpl),
                objectives: objectives,
                objectiveProgressSummary: QuestBoardViewModelShared.BuildObjectiveProgressSummary(0, objectives.Count, labels.ProgressSummaryTemplate),
                rewardGroups: QuestBoardViewModelShared.BuildRewardDisplayGroups(new[] { quest.Rewards }, isSpecialItemTpl, dependentUnlockRewards),
                statusQuestIds: new[] { questId }));
        }

        return details;
    }

    private static IReadOnlyList<QuestBoardQuestObjectiveLineModel> BuildDetailObjectiveLines(IReadOnlyList<QuestConditionNodeDto>? objectives)
    {
        var flattened = QuestBoardViewModelShared.FlattenObjectives(objectives).ToList();
        var lines = new List<QuestBoardQuestObjectiveLineModel>(flattened.Count);
        for (var index = 0; index < flattened.Count; index++)
        {
            var objective = flattened[index];
            lines.Add(new QuestBoardQuestObjectiveLineModel(
                ObjectiveId: objective.ObjectiveId ?? string.Empty,
                ConditionId: objective.ConditionId ?? string.Empty,
                ObjectiveNumber: (index + 1).ToString(CultureInfo.InvariantCulture),
                Map: objective.Map,
                Text: objective.ConditionText ?? "(No description)",
                IsOptional: false,
                IsOffMap: false,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, flattened.Count)));
        }

        return lines;
    }

    private sealed record GraphBuildData(
        IReadOnlyDictionary<string, GraphQuest> QuestById,
        IReadOnlyDictionary<string, List<string>> Outgoing,
        IReadOnlyList<string> Topo,
        int MaxDepth,
        IReadOnlyDictionary<string, List<string>> SameTraderOutgoing,
        IReadOnlyDictionary<string, List<string>> SameTraderIncoming,
        IReadOnlyDictionary<string, GraphNodePlacementPlan> PlacementsByQuestId,
        IReadOnlyDictionary<string, int> MaxAbsRailByTrader,
        IReadOnlyDictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>> DepthBuckets);

    private sealed record GraphPlacementData(
        IReadOnlyDictionary<string, GraphNodePlacementPlan> PlacementsByQuestId,
        IReadOnlyDictionary<string, int> MaxAbsRailByTrader);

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
        bool IsCrossTraderEdge,
        bool IsPrimaryEdge,
        bool IsBackboneEdge,
        bool IsSecondarySameTraderEdge);

    private enum GraphNodeRole
    {
        Backbone,
        ChapterRoot,
        Branch,
        DetachedRoot,
    }

    private sealed record GraphNodePlacementPlan(
        int Rail,
        GraphNodeRole Role,
        int BackboneOrder,
        string? PrimaryParentQuestId);

    private sealed record GraphFamilySpec(
        string RootQuestId,
        GraphNodeRole RootRole,
        int PreferredSide,
        string? PrimaryParentQuestId,
        int RootOrder);

    private sealed record GraphFamilyBlock(
        string RootQuestId,
        GraphNodeRole RootRole,
        int PreferredSide,
        string? PrimaryParentQuestId,
        int RootOrder,
        int MinDepth,
        int MaxDepth,
        int Width,
        int LongestPath,
        int DescendantCount,
        IReadOnlyDictionary<string, int> LocalRailOffsetByQuestId,
        IReadOnlyDictionary<string, GraphNodeRole> RoleByQuestId,
        IReadOnlyDictionary<string, string?> PrimaryParentByQuestId);

    private sealed record GraphPackedBlockState(
        int MaxDepth,
        int BaseRail,
        int Width);


    private sealed record GraphTraderDepthBand(
        int Depth,
        int RowCount,
        int NodeCount,
        int LinearNodeCount,
        bool HasBackboneNode,
        bool HasDetachedNode)
    {
        public bool IsPureLinear => NodeCount == 1 && LinearNodeCount == 1 && !HasDetachedNode;

        public bool IsCompact => RowCount == 1 && NodeCount <= 2 && LinearNodeCount == NodeCount;
    }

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
        int? AcceptDelaySecondsMax);
}
