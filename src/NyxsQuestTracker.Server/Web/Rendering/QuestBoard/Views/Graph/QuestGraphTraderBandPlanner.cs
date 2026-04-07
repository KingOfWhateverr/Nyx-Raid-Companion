using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestGraphTraderBandPlanner
{
    internal GraphPlacementData BuildPlacementPlans(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, GraphQuest> questById,
        IReadOnlyDictionary<string, List<string>> sameTraderIncoming,
        IReadOnlyDictionary<string, List<string>> sameTraderOutgoing,
        IReadOnlyDictionary<string, int> depth)
    {
        var metrics = new GraphPathMetrics(sameTraderOutgoing);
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
                maxAbsRailByTrader[trader.TraderId] = QuestGraphLayoutMetrics.MinLaneHalfSpan;
                continue;
            }

            var orderedQuestIds = OrderQuestIdsByGraphScore(traderQuestIds, questById, metrics, depth);
            var roots = traderQuestIds
                .Where(questId => sameTraderIncoming[questId].Count == 0)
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

            maxAbsRailByTrader[trader.TraderId] = Math.Max(QuestGraphLayoutMetrics.MinLaneHalfSpan, maxAbsRail);
        }

        return new GraphPlacementData(
            PlacementsByQuestId: placementsByQuestId,
            MaxAbsRailByTrader: maxAbsRailByTrader);
    }

    internal IReadOnlyDictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>> BuildDepthBuckets(
        IEnumerable<GraphQuest> quests,
        IReadOnlyDictionary<string, int> depth,
        IReadOnlyDictionary<string, GraphNodePlacementPlan> placementsByQuestId,
        IReadOnlyDictionary<string, List<string>> sameTraderOutgoing)
    {
        var metrics = new GraphPathMetrics(sameTraderOutgoing);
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

    internal Dictionary<string, Dictionary<int, int>> ComputeDepthTopByTrader(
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
                previousBottom = currentTop + QuestGraphLayoutMetrics.ComputeBandContentHeight(band.RowCount);
                previousBand = band;
            }

            result[trader.TraderId] = topByDepth;
        }

        return result;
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

    private static int GetNodeRoleOrder(GraphNodeRole role)
        => role switch
        {
            GraphNodeRole.Backbone => 0,
            GraphNodeRole.ChapterRoot => 1,
            GraphNodeRole.Branch => 2,
            _ => 3,
        };

    private static int GetPackedRoleOrder(GraphNodeRole role)
        => role switch
        {
            GraphNodeRole.Branch => 0,
            GraphNodeRole.ChapterRoot => 1,
            GraphNodeRole.DetachedRoot => 2,
            _ => 3,
        };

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
}
