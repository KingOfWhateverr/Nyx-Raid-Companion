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
    int QuestCount,
    int HeaderX,
    int LaneX,
    int LaneWidth,
    int CenterRailX,
    string TraderSlug);

internal sealed record QuestBoardGlobalGraphDividerModel(
    int LeftX,
    string LeftTraderId,
    string LeftTraderSlug,
    int RightX,
    string RightTraderId,
    string RightTraderSlug,
    int BottomY);

internal sealed record QuestBoardGlobalGraphEdgeModel(
    string SourceQuestId,
    string TargetQuestId,
    string TraderId,
    string TraderSlug,
    bool IsCollectorEdge,
    bool IsCollectorOwnerEdge,
    bool IsNetworkProviderEdge,
    bool IsNetworkProviderOwnerEdge,
    bool IsCrossTraderEdge,
    bool IsPrimaryEdge,
    bool IsBackboneEdge,
    bool IsSecondarySameTraderEdge,
    string PathData);

internal sealed record QuestBoardGlobalGraphNodeModel(
    string PaneKey,
    string QuestId,
    IReadOnlyList<string> StatusQuestIds,
    string TraderId,
    string Title,
    string Meta,
    bool IsCollector,
    bool IsEventQuest,
    bool IsBackbone,
    bool IsChapterRoot,
    bool IsDetachedRoot,
    int X,
    int Y,
    int Width,
    int Height,
    int StatusBadgeX,
    int StatusBadgeY,
    int EventBadgeX,
    int EventBadgeY);
