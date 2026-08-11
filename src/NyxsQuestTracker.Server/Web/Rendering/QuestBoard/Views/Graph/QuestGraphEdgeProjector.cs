using System;
using System.Collections.Generic;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestGraphEdgeProjector
{
    internal const string NetworkProviderPart1QuestId = "625d6ff5ddc94657c21a1625";

    internal static List<QuestBoardGlobalGraphEdgeModel> Build(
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
                    TraderId: sourceQuest.TraderId,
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
        var isCollectorEdge = IsSpecialQuestEdge(sourceQuestId, targetQuestId, CollectorItemsFilter.CollectorQuestId);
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
            IsCollectorOwnerEdge: isCollectorEdge && IsOwnerEdge(targetQuestId, CollectorItemsFilter.CollectorQuestId, sourceQuest, targetQuest, "Fence"),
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
        var sourceCenterX = sourcePosition.X + (QuestGraphLayoutMetrics.NodeWidth / 2);
        var sourceLeftX = sourcePosition.X;
        var sourceRightX = sourcePosition.X + QuestGraphLayoutMetrics.NodeWidth;
        var sourceTopY = sourcePosition.Y;
        var sourceMidY = sourcePosition.Y + (QuestGraphLayoutMetrics.NodeHeight / 2);
        var sourceBottomY = sourcePosition.Y + QuestGraphLayoutMetrics.NodeHeight;

        var targetCenterX = targetPosition.X + (QuestGraphLayoutMetrics.NodeWidth / 2);
        var targetLeftX = targetPosition.X;
        var targetRightX = targetPosition.X + QuestGraphLayoutMetrics.NodeWidth;
        var targetTopY = targetPosition.Y;
        var targetMidY = targetPosition.Y + (QuestGraphLayoutMetrics.NodeHeight / 2);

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
}
