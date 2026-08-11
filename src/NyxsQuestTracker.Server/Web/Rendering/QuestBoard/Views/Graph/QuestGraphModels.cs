using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestGraphLayoutMetrics
{
    internal const int MarginX = 26;
    internal const int NodeWidth = 320;
    internal const int NodeHeight = 54;
    internal const int ColumnGap = 18;
    internal const int LaneGap = 54;
    internal const int RowHeight = 74;
    internal const int MinLaneHalfSpan = 1;

    internal static int ComputeBandContentHeight(int rowCount)
        => NodeHeight + System.Math.Max(0, rowCount - 1) * RowHeight;
}

internal sealed record GraphBuildData(
    IReadOnlyDictionary<string, GraphQuest> QuestById,
    IReadOnlyDictionary<string, List<string>> Outgoing,
    IReadOnlyList<string> Topo,
    int MaxDepth,
    IReadOnlyDictionary<string, List<string>> SameTraderOutgoing,
    IReadOnlyDictionary<string, List<string>> SameTraderIncoming,
    IReadOnlyDictionary<string, GraphNodePlacementPlan> PlacementsByQuestId,
    IReadOnlyDictionary<string, int> MaxAbsRailByTrader,
    IReadOnlyDictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>> DepthBuckets);

internal sealed record GraphPlacementData(
    IReadOnlyDictionary<string, GraphNodePlacementPlan> PlacementsByQuestId,
    IReadOnlyDictionary<string, int> MaxAbsRailByTrader);

internal sealed record GraphLayoutData(
    IReadOnlyList<QuestBoardGlobalGraphLaneModel> Lanes,
    IReadOnlyList<QuestBoardGlobalGraphDividerModel> Dividers,
    IReadOnlyDictionary<string, (int X, int Y)> Positions,
    int SvgWidth,
    int SvgHeight);

internal sealed record GraphEdgeFlags(
    bool IsCollectorEdge,
    bool IsCollectorOwnerEdge,
    bool IsNetworkProviderEdge,
    bool IsNetworkProviderOwnerEdge,
    bool IsCrossTraderEdge,
    bool IsPrimaryEdge,
    bool IsBackboneEdge,
    bool IsSecondarySameTraderEdge);

internal enum GraphNodeRole
{
    Backbone,
    ChapterRoot,
    Branch,
    DetachedRoot,
}

internal sealed record GraphNodePlacementPlan(
    int Rail,
    GraphNodeRole Role,
    int BackboneOrder,
    string? PrimaryParentQuestId);

internal sealed record GraphFamilySpec(
    string RootQuestId,
    GraphNodeRole RootRole,
    int PreferredSide,
    string? PrimaryParentQuestId,
    int RootOrder);

internal sealed record GraphFamilyBlock(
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

internal sealed record GraphPackedBlockState(
    int MaxDepth,
    int BaseRail,
    int Width);

internal sealed record GraphTraderDepthBand(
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

internal sealed record GraphQuest(
    string QuestId,
    string Title,
    string TraderId,
    string TraderName,
    int? MinLevel,
    IReadOnlyList<string> PrereqIds,
    int? AcceptDelaySecondsMin,
    int? AcceptDelaySecondsMax,
    QuestEventMetadataDto? Event = null);
