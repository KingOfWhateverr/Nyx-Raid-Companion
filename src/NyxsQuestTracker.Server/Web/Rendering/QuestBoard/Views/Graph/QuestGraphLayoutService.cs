using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestGraphLayoutService
{
    private readonly QuestGraphTraderBandPlanner _traderBandPlanner = new();

    internal GraphLayoutData Build(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph)
    {
        var laneHalfSpanByTrader = graph.MaxAbsRailByTrader;
        var laneXByTrader = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var questCountByTrader = graph.QuestById.Values
            .GroupBy(quest => quest.TraderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var lanes = BuildLaneModels(traders, laneHalfSpanByTrader, questCountByTrader, laneXByTrader);
        var positions = BuildPositions(traders, graph, laneHalfSpanByTrader, laneXByTrader);
        var svgHeight = ComputeSvgHeight(positions);

        return new GraphLayoutData(
            Lanes: lanes,
            Dividers: BuildDividerModels(lanes, svgHeight),
            Positions: positions,
            SvgWidth: ComputeSvgWidth(lanes),
            SvgHeight: svgHeight);
    }

    private static int ComputeSvgWidth(IReadOnlyList<QuestBoardGlobalGraphLaneModel> lanes)
        => lanes.Count == 0
            ? QuestGraphLayoutMetrics.MarginX * 2
            : lanes[^1].LaneX + lanes[^1].LaneWidth + QuestGraphLayoutMetrics.MarginX;

    private static int ComputeSvgHeight(IReadOnlyDictionary<string, (int X, int Y)> positions)
        => positions.Count == 0
            ? 86
            : positions.Values.Max(position => position.Y + QuestGraphLayoutMetrics.NodeHeight) + 26;

    private static List<QuestBoardGlobalGraphLaneModel> BuildLaneModels(
        IReadOnlyList<QuestTreeTraderDto> traders,
        IReadOnlyDictionary<string, int> laneHalfSpanByTrader,
        IReadOnlyDictionary<string, int> questCountByTrader,
        IDictionary<string, int> laneXByTrader)
    {
        var lanes = new List<QuestBoardGlobalGraphLaneModel>(traders.Count);
        var xCursor = QuestGraphLayoutMetrics.MarginX;

        foreach (var trader in traders)
        {
            var halfSpan = laneHalfSpanByTrader.TryGetValue(trader.TraderId, out var configuredHalfSpan)
                ? configuredHalfSpan
                : QuestGraphLayoutMetrics.MinLaneHalfSpan;
            var laneColumns = (halfSpan * 2) + 1;
            var laneWidth = (laneColumns * QuestGraphLayoutMetrics.NodeWidth)
                + ((laneColumns - 1) * QuestGraphLayoutMetrics.ColumnGap);
            var headerX = xCursor + (laneWidth / 2);
            var centerRailX = xCursor
                + (halfSpan * (QuestGraphLayoutMetrics.NodeWidth + QuestGraphLayoutMetrics.ColumnGap))
                + (QuestGraphLayoutMetrics.NodeWidth / 2);

            laneXByTrader[trader.TraderId] = xCursor;
            lanes.Add(new QuestBoardGlobalGraphLaneModel(
                TraderId: trader.TraderId,
                Label: string.IsNullOrWhiteSpace(trader.Name) ? "(Unknown trader)" : trader.Name!,
                QuestCount: questCountByTrader.TryGetValue(trader.TraderId, out var questCount) ? questCount : 0,
                HeaderX: headerX,
                LaneX: xCursor,
                LaneWidth: laneWidth,
                CenterRailX: centerRailX,
                TraderSlug: QuestBoardViewModelShared.TraderCssSlug(trader.Name)));
            xCursor += laneWidth + QuestGraphLayoutMetrics.LaneGap;
        }

        return lanes;
    }

    private Dictionary<string, (int X, int Y)> BuildPositions(
        IReadOnlyList<QuestTreeTraderDto> traders,
        GraphBuildData graph,
        IReadOnlyDictionary<string, int> laneHalfSpanByTrader,
        IReadOnlyDictionary<string, int> laneXByTrader)
    {
        var positions = new Dictionary<string, (int X, int Y)>(StringComparer.OrdinalIgnoreCase);
        var depthTopByTrader = _traderBandPlanner.ComputeDepthTopByTrader(traders, graph);

        foreach (var trader in traders)
        {
            var laneX = laneXByTrader[trader.TraderId];
            var laneHalfSpan = laneHalfSpanByTrader.TryGetValue(trader.TraderId, out var configuredHalfSpan)
                ? configuredHalfSpan
                : QuestGraphLayoutMetrics.MinLaneHalfSpan;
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
                    var x = laneX + (columnIndex * (QuestGraphLayoutMetrics.NodeWidth + QuestGraphLayoutMetrics.ColumnGap));

                    for (var row = 0; row < railEntry.Value.Count; row++)
                    {
                        positions[railEntry.Value[row].QuestId] = (
                            x,
                            bandTop + (row * QuestGraphLayoutMetrics.RowHeight));
                    }
                }
            }
        }

        return positions;
    }

    private static List<QuestBoardGlobalGraphDividerModel> BuildDividerModels(
        IReadOnlyList<QuestBoardGlobalGraphLaneModel> lanes,
        int svgHeight)
    {
        var dividers = new List<QuestBoardGlobalGraphDividerModel>();
        for (var i = 0; i < lanes.Count - 1; i++)
        {
            var left = lanes[i];
            var splitX = left.LaneX + left.LaneWidth + (QuestGraphLayoutMetrics.LaneGap / 2);
            dividers.Add(new QuestBoardGlobalGraphDividerModel(
                LeftX: splitX - 1,
                LeftTraderId: left.TraderId,
                LeftTraderSlug: left.TraderSlug,
                RightX: splitX + 1,
                RightTraderId: lanes[i + 1].TraderId,
                RightTraderSlug: lanes[i + 1].TraderSlug,
                BottomY: svgHeight));
        }

        return dividers;
    }
}
