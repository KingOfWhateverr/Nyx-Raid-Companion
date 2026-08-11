using System;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardGlobalGraphViewRenderer
{
    private static readonly QuestBoardGlobalGraphViewModelBuilder Builder = new();

    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        if (ctx.Snapshot is null)
        {
            sb.Append("<p class=\"dim\">No snapshot available.</p>");
            return;
        }

        Render(sb, ctx.Snapshot, ctx.Html, ctx.GlobalLocaleValue, ctx.IsSpecialItemTpl, ctx.MapDisplayName);
    }

    internal static void Render(StringBuilder sb, QuestTreeIndexResponseDto snapshot)
        => Render(
            sb,
            snapshot,
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            static _ => null,
            static _ => false,
            QuestBoardRenderHelpers.MapDisplayName);

    internal static void Render(
        StringBuilder sb,
        QuestTreeIndexResponseDto snapshot,
        Func<string?, string> html,
        Func<string, string?> globalLocaleValue,
        Func<string, bool> isSpecialItemTpl,
        Func<string, string> mapDisplayName)
    {
        var model = Builder.Build(snapshot, globalLocaleValue, isSpecialItemTpl);
        var firstLane = model.Lanes.Count > 0 ? model.Lanes[0] : null;
        var firstNode = model.Nodes.Count > 0 ? model.Nodes[0] : null;

        sb.Append("<section class=\"qbGraphExplorer\" aria-labelledby=\"qbGraphExplorerTitle\">");
        sb.Append("<div class=\"qbGraphOverview\"><div class=\"qbGraphOverviewCopy\">");
        sb.Append("<div class=\"qbGraphEyebrow\">Quest explorer</div>");
        sb.Append("<h2 id=\"qbGraphExplorerTitle\">Trace unlock paths by trader</h2>");
        sb.Append("<p id=\"qbGraphInstructions\">Choose a trader to jump between quest lanes. Progress flows from top to bottom; select any quest to keep its full requirements and rewards beside the graph.</p>");
        sb.Append("</div><div class=\"qbGraphOverviewStats\" aria-label=\"Graph overview\">");
        AppendOverviewStat(sb, model.Nodes.Count, "quest", "quests");
        AppendOverviewStat(sb, model.Lanes.Count, "trader", "traders");
        AppendOverviewStat(sb, model.Edges.Count, "link", "links");
        sb.Append("</div></div>");

        sb.Append("<div class=\"qbGraphLegend\" aria-label=\"Graph legend\">");
        sb.Append("<span class=\"qbGraphLegendTitle\">Legend</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendNode is-main\" aria-hidden=\"true\"></span>Main progression</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendNode is-root\" aria-hidden=\"true\"></span>Branch start</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendLine is-primary\" aria-hidden=\"true\"></span>Primary unlock</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendLine is-related\" aria-hidden=\"true\"></span>Related / cross-trader</span>");
        sb.Append("</div>");

        sb.Append("<div class=\"graphcontrols qbGraphControls\" aria-label=\"Graph display options\">");
        sb.Append("<span class=\"qbGraphControlsLabel\">Connections</span>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCollectorEdges\" /> Collector connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleNetworkProviderEdges\" checked=\"checked\" /> Network Provider Pt.1 connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCrossTraderEdges\" /> Hide cross-trader connections</label>");
        sb.Append("<span class=\"qbGraphControlsSpacer\" aria-hidden=\"true\"></span>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphCenterSelection\" data-qb-graph-center-selection=\"1\" aria-controls=\"qbQuestGraphViewport\"");
        if (firstNode is null)
        {
            sb.Append(" disabled");
        }

        sb.Append(">Center selected</button>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphInspectorToggle\" data-qb-graph-inspector-toggle=\"1\" aria-controls=\"qbGraphInspector\" aria-expanded=\"true\">Hide details</button>");
        sb.Append("</div>");

        sb.Append("<nav class=\"qbTraderNav\" data-qb-trader-nav=\"1\" aria-label=\"Trader navigation\">");
        sb.Append("<div class=\"qbTraderNavLeading\">");
        sb.Append("<span class=\"qbTraderNavLabel\">Trader focus</span>");
        sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton qbTraderNavStep\" data-qb-trader-nav-prev=\"1\" aria-label=\"Previous trader\" title=\"Previous trader\"><span aria-hidden=\"true\">&#8592;</span><span class=\"qbTraderNavActionText\">Previous</span></button>");
        sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton qbTraderNavStep\" data-qb-trader-nav-next=\"1\" aria-label=\"Next trader\" title=\"Next trader\"><span class=\"qbTraderNavActionText\">Next</span><span aria-hidden=\"true\">&#8594;</span></button>");
        sb.Append("<span class=\"qbTraderNavContext\" data-qb-trader-context=\"1\">");
        if (firstLane is null)
        {
            sb.Append("No trader lanes");
        }
        else
        {
            sb.Append("Viewing <strong data-qb-trader-context-name=\"1\">")
                .Append(html(firstLane.Label))
                .Append("</strong> <span data-qb-trader-context-position=\"1\">1 of ")
                .Append(model.Lanes.Count)
                .Append("</span>");
        }

        sb.Append("</span>");
        sb.Append("</div>");
        sb.Append("<div class=\"qbTraderNavListWrap\">");
        sb.Append("<div class=\"qbTraderNavList\" role=\"tablist\" aria-label=\"Trader list\">");
        for (var i = 0; i < model.Lanes.Count; i++)
        {
            var lane = model.Lanes[i];
            sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton qbTraderNavJump");
            if (i == 0)
            {
                sb.Append(" is-active");
            }

            sb.Append("\" role=\"tab\" aria-selected=\"")
                .Append(i == 0 ? "true" : "false")
                .Append("\" tabindex=\"")
                .Append(i == 0 ? "0" : "-1")
                .Append("\" aria-controls=\"qbQuestGraphViewport\" aria-label=\"")
                .Append(html(lane.Label))
                .Append(", ")
                .Append(lane.QuestCount)
                .Append(lane.QuestCount == 1 ? " quest" : " quests")
                .Append("\" data-qb-trader-nav-target=\"")
                .Append(html(lane.TraderId))
                .Append("\" data-qb-trader-label=\"")
                .Append(html(lane.Label))
                .Append("\" data-qb-trader-center=\"")
                .Append(lane.CenterRailX)
                .Append("\"><span class=\"qbTraderNavName\">")
                .Append(html(lane.Label))
                .Append("</span><span class=\"qbTraderNavCount\" aria-hidden=\"true\">")
                .Append(lane.QuestCount)
                .Append("</span></button>");
        }
        sb.Append("</div>");
        sb.Append("</div>");
        sb.Append("</nav>");

        sb.Append("<div class='qbGraphPane' data-qb-quest-pane='1'");
        if (!string.IsNullOrWhiteSpace(model.InitialPaneKey))
        {
            sb.Append(" data-qb-active-pane-key='").Append(html(model.InitialPaneKey)).Append("'");
        }

        sb.Append(">\n");
        sb.Append("<div class='qbGraphCanvasCard'>");
        sb.Append("<div class=\"qbGraphViewportBar\"><div class=\"qbGraphViewportContext\"><span>Focused lane</span><strong data-qb-graph-focus-label=\"1\">")
            .Append(html(firstLane?.Label ?? "None"))
            .Append("</strong></div><div class=\"qbGraphViewportContext qbGraphSelectionContext\"><span>Selected quest</span><strong data-qb-graph-selection-label=\"1\">")
            .Append(html(firstNode?.Title ?? "None"))
            .Append("</strong></div></div>");
        sb.Append("<div class='graphwrap' id='qbQuestGraphViewport' role='region' tabindex='0' aria-label='Scrollable quest dependency graph' aria-describedby='qbGraphInstructions'>");
        sb.Append("<svg class=\"graphsvg\" xmlns=\"http://www.w3.org/2000/svg\" role=\"group\" aria-label=\"Global quest dependency graph\" width=\"")
            .Append(model.SvgWidth)
            .Append("\" height=\"")
            .Append(model.SvgHeight)
            .Append("\" viewBox=\"0 0 ")
            .Append(model.SvgWidth)
            .Append(' ')
            .Append(model.SvgHeight)
            .Append("\">");
        sb.Append("<defs><marker id=\"arrow\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"6\" markerHeight=\"6\" orient=\"auto-start-reverse\"><path d=\"M 0 0 L 10 5 L 0 10 z\" fill=\"context-stroke\" /></marker></defs>");

        foreach (var lane in model.Lanes)
        {
            sb.Append("<text class=\"graphtrader trader-")
                .Append(html(lane.TraderSlug))
                .Append("\" data-qb-trader-key=\"")
                .Append(html(lane.TraderId))
                .Append("\" x=\"")
                .Append(lane.HeaderX)
                .Append("\" y=\"28\">")
                .Append(html(lane.Label))
                .Append("</text>");
            sb.Append("<line class=\"graphcenterrail trader-")
                .Append(html(lane.TraderSlug))
                .Append("\" data-qb-trader-key=\"")
                .Append(html(lane.TraderId))
                .Append("\" x1=\"")
                .Append(lane.CenterRailX)
                .Append("\" y1=\"40\" x2=\"")
                .Append(lane.CenterRailX)
                .Append("\" y2=\"")
                .Append(model.SvgHeight)
                .Append("\" />");
        }

        foreach (var divider in model.Dividers)
        {
            sb.Append("<line class=\"graphdivider trader-")
                .Append(html(divider.LeftTraderSlug))
                .Append("\" data-qb-trader-key=\"")
                .Append(html(divider.LeftTraderId))
                .Append("\" x1=\"")
                .Append(divider.LeftX)
                .Append("\" y1=\"40\" x2=\"")
                .Append(divider.LeftX)
                .Append("\" y2=\"")
                .Append(divider.BottomY)
                .Append("\" />");
            sb.Append("<line class=\"graphdivider trader-")
                .Append(html(divider.RightTraderSlug))
                .Append("\" data-qb-trader-key=\"")
                .Append(html(divider.RightTraderId))
                .Append("\" x1=\"")
                .Append(divider.RightX)
                .Append("\" y1=\"40\" x2=\"")
                .Append(divider.RightX)
                .Append("\" y2=\"")
                .Append(divider.BottomY)
                .Append("\" />");
        }

        foreach (var edge in model.Edges)
        {
            sb.Append("<path class=\"graphedge trader-")
                .Append(html(edge.TraderSlug));
            if (edge.IsCollectorEdge) sb.Append(" edge-collector");
            if (edge.IsCollectorOwnerEdge) sb.Append(" edge-collector-owner");
            if (edge.IsNetworkProviderEdge) sb.Append(" edge-netprov");
            if (edge.IsNetworkProviderOwnerEdge) sb.Append(" edge-netprov-owner");
            if (edge.IsCrossTraderEdge) sb.Append(" edge-cross");
            if (edge.IsBackboneEdge) sb.Append(" edge-backbone");
            else if (edge.IsPrimaryEdge) sb.Append(" edge-primary");
            else if (edge.IsSecondarySameTraderEdge) sb.Append(" edge-secondary");
            sb.Append("\" data-qb-trader-key=\"")
                .Append(html(edge.TraderId))
                .Append("\" marker-end=\"url(#arrow)\" d=\"")
                .Append(edge.PathData)
                .Append("\" />");
        }

        foreach (var node in model.Nodes)
        {
            sb.Append("<g class='graphnodewrap");
            if (node.IsCollector)
            {
                sb.Append(" collector");
            }

            if (node.IsBackbone)
            {
                sb.Append(" node-backbone");
            }
            else if (node.IsChapterRoot)
            {
                sb.Append(" node-chapter-root");
            }
            else if (node.IsDetachedRoot)
            {
                sb.Append(" node-detached-root");
            }
            else
            {
                sb.Append(" node-branch");
            }

            sb.Append("' data-qb-quest-row='1' data-qb-trader-key='")
                .Append(html(node.TraderId))
                .Append("' data-qb-quest-title='")
                .Append(html(node.Title))
                .Append("' aria-label='")
                .Append(html(string.Concat(node.Title, ", ", node.Meta)))
                .Append("' data-qb-pane-key='")
                .Append(html(node.PaneKey))
                .Append("' data-quest-id='")
                .Append(html(node.QuestId))
                .Append("' data-quest-ids='")
                .Append(html(string.Join(",", node.StatusQuestIds)))
                .Append("' tabindex='0' role='button'>");
            sb.Append("<rect class=\"graphnode\" x=\"").Append(node.X).Append("\" y=\"").Append(node.Y).Append("\" width=\"")
                .Append(node.Width).Append("\" height=\"").Append(node.Height).Append("\" rx=\"10\" ry=\"10\" />");
            sb.Append("<text class=\"graphlabel\" x=\"").Append(node.X + 10).Append("\" y=\"").Append(node.Y + 22).Append("\">")
                .Append(html(node.Title)).Append("</text>");
            sb.Append("<text class=\"graphmeta\" x=\"").Append(node.X + 10).Append("\" y=\"").Append(node.Y + 40).Append("\">")
                .Append(html(node.Meta)).Append("</text>");
            sb.Append("<g class=\"graphStatusBadge is-status-inactive\" data-quest-id=\"").Append(html(node.QuestId)).Append("\" data-quest-ids=\"")
                .Append(html(string.Join(",", node.StatusQuestIds))).Append("\" transform=\"translate(")
                .Append(node.StatusBadgeX).Append(',').Append(node.StatusBadgeY).Append(")\">");
            sb.Append("<rect class=\"graphStatusBadgeRect\" x=\"0\" y=\"0\" width=\"118\" height=\"16\" rx=\"6\" ry=\"6\"></rect>");
            sb.Append("<text class=\"graphStatusBadgeText\" x=\"59\" y=\"8\">Locked</text></g>");
            if (node.IsEventQuest)
            {
                sb.Append("<g class=\"graphEventBadge\" transform=\"translate(")
                    .Append(node.EventBadgeX).Append(',').Append(node.EventBadgeY).Append(")\">");
                sb.Append("<rect class=\"graphEventBadgeRect\" x=\"0\" y=\"0\" width=\"56\" height=\"16\" rx=\"6\" ry=\"6\"></rect>");
                sb.Append("<text class=\"graphEventBadgeText\" x=\"28\" y=\"8\">Event</text></g>");
            }

            sb.Append("</g>");
        }

        sb.Append("</svg></div></div>");
        sb.Append("<aside class='qbQuestPaneInfo qbGraphInspector' id='qbGraphInspector' aria-label='Selected quest details'><div class='qbQuestPaneInfoInner'>");
        if (model.Details.Count == 0)
        {
            QuestBoardQuestDetailRenderer.AppendEmptyState(sb, html, "Quest details", "No quest details are available for the current graph.");
        }
        else
        {
            for (var i = 0; i < model.Details.Count; i++)
            {
                QuestBoardQuestDetailRenderer.AppendQuestDetail(sb, html, mapDisplayName, model.SectionLabels, model.Details[i], i == 0);
            }
        }

        sb.Append("</div></aside></div></section>");
        AppendClientScript(sb);
    }

    private static void AppendOverviewStat(StringBuilder sb, int value, string singularLabel, string pluralLabel)
    {
        sb.Append("<span class=\"qbGraphOverviewStat\"><strong>")
            .Append(value)
            .Append("</strong><span>")
            .Append(value == 1 ? singularLabel : pluralLabel)
            .Append("</span></span>");
    }

    private static void AppendClientScript(StringBuilder sb)
    {
        QuestBoardInlineAssetRenderer.AppendScriptReference(sb, "/questboard/js/graph.js");
    }
}
