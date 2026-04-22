using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardGlobalGraphViewModelBuilder
{
    private static readonly QuestGraphLayoutService LayoutService = new();

    internal QuestBoardGlobalGraphRenderModel Build(
        QuestTreeIndexResponseDto snapshot,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl)
    {
        var traders = OrderTraders(snapshot);
        var graph = QuestGraphExtractionService.Build(traders);
        var layout = LayoutService.Build(traders, graph);
        var questById = QuestBoardViewModelShared.BuildQuestById(traders.SelectMany(t => t.Quests));
        var dependentsByQuestId = QuestBoardViewModelShared.BuildDependentsByQuestId(questById);
        var labels = QuestBoardViewModelShared.BuildSectionLabels(globalLocaleValue);
        var details = QuestGraphDetailFactory.Build(
            graph.Topo,
            questById,
            graph.QuestById,
            dependentsByQuestId,
            labels,
            isSpecialItemTpl,
            globalLocaleValue);

        return new QuestBoardGlobalGraphRenderModel(
            SectionLabels: labels,
            Lanes: layout.Lanes,
            Dividers: layout.Dividers,
            Edges: QuestGraphEdgeProjector.Build(graph, layout.Positions),
            Nodes: QuestGraphNodeProjector.Build(graph, layout.Positions, globalLocaleValue),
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
}
