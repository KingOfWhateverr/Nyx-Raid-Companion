using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

internal sealed record QuestBoardGlobalGraphRenderModel(
    QuestPaneSectionLabelsModel SectionLabels,
    IReadOnlyList<QuestBoardGlobalGraphLaneModel> Lanes,
    IReadOnlyList<QuestBoardGlobalGraphDividerModel> Dividers,
    IReadOnlyList<QuestBoardGlobalGraphEdgeModel> Edges,
    IReadOnlyList<QuestBoardGlobalGraphNodeModel> Nodes,
    IReadOnlyList<QuestBoardQuestDetailModel> Details,
    string? InitialPaneKey,
    int SvgWidth,
    int SvgHeight);

internal sealed record QuestBoardGlobalGraphLaneModel(
    string TraderId,
    string Label,
    int HeaderX,
    int LaneX,
    int LaneWidth,
    string TraderSlug);

internal sealed record QuestBoardGlobalGraphDividerModel(
    int LeftX,
    string LeftTraderSlug,
    int RightX,
    string RightTraderSlug,
    int BottomY);

internal sealed record QuestBoardGlobalGraphEdgeModel(
    string SourceQuestId,
    string TargetQuestId,
    string TraderSlug,
    bool IsCollectorEdge,
    bool IsCollectorOwnerEdge,
    bool IsNetworkProviderEdge,
    bool IsNetworkProviderOwnerEdge,
    bool IsCrossTraderEdge,
    int X1,
    int Y1,
    int C1X,
    int C1Y,
    int C2X,
    int C2Y,
    int X2,
    int Y2);

internal sealed record QuestBoardGlobalGraphNodeModel(
    string PaneKey,
    string QuestId,
    IReadOnlyList<string> StatusQuestIds,
    string Title,
    string Meta,
    bool IsCollector,
    bool IsEventQuest,
    int X,
    int Y,
    int Width,
    int Height,
    int StatusBadgeX,
    int StatusBadgeY,
    int EventBadgeX,
    int EventBadgeY);
