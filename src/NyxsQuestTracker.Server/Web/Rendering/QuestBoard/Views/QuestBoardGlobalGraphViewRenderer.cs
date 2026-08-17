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
        var firstNode = model.Nodes.Count > 0 ? model.Nodes[0] : null;

        sb.Append("<section class=\"qbGraphExplorer\" aria-label=\"Quest tree\">");

        sb.Append("<div class=\"graphcontrols qbGraphControls qbGraphToolbar\" aria-label=\"Graph display options and legend\">");
        sb.Append("<span class=\"qbGraphControlsLabel\">Connections</span>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCollectorEdges\" /> Collector connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleNetworkProviderEdges\" checked=\"checked\" /> Network Provider Pt.1 connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCrossTraderEdges\" /> Hide cross-trader connections</label>");
        sb.Append("<span class=\"qbGraphToolbarDivider\" aria-hidden=\"true\"></span>");
        sb.Append("<span class=\"qbGraphLegendTitle\">Legend</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendNode is-main\" aria-hidden=\"true\"></span>Main progression</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendNode is-root\" aria-hidden=\"true\"></span>Branch start</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendLine is-primary\" aria-hidden=\"true\"></span>Primary unlock</span>");
        sb.Append("<span class=\"qbGraphLegendItem\"><span class=\"qbGraphLegendLine is-related\" aria-hidden=\"true\"></span>Related / cross-trader</span>");
        sb.Append("<span class=\"qbGraphControlsSpacer\" aria-hidden=\"true\"></span>");
        sb.Append("<div class=\"qbGraphZoomControls\" role=\"group\" aria-label=\"Graph zoom\">");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphZoomButton\" data-qb-graph-zoom-out=\"1\" aria-label=\"Zoom out\" aria-keyshortcuts=\"-\">&minus;</button>");
        sb.Append("<output class=\"qbGraphZoomLevel\" data-qb-graph-zoom-level=\"1\" aria-label=\"Graph zoom level\">100%</output>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphZoomButton\" data-qb-graph-zoom-in=\"1\" aria-label=\"Zoom in\" aria-keyshortcuts=\"+\">+</button>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphFitButton\" data-qb-graph-fit=\"1\" aria-keyshortcuts=\"F\">Fit</button>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphResetButton\" data-qb-graph-reset=\"1\" aria-keyshortcuts=\"0\">Reset</button></div>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphCenterSelection\" data-qb-graph-center-selection=\"1\" aria-controls=\"qbQuestGraphViewport\" aria-keyshortcuts=\"C\"");
        if (firstNode is null)
        {
            sb.Append(" disabled");
        }

        sb.Append(">Center selected</button>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphShortcutsButton\" data-qb-graph-shortcuts-open=\"1\" aria-haspopup=\"dialog\" aria-controls=\"qbGraphShortcutsDialog\" aria-keyshortcuts=\"?\">Shortcuts</button>");
        sb.Append("</div>");

        sb.Append("<div class='qbGraphPane' data-qb-quest-pane='1'");
        if (!string.IsNullOrWhiteSpace(model.InitialPaneKey))
        {
            sb.Append(" data-qb-active-pane-key='").Append(html(model.InitialPaneKey)).Append("'");
        }

        sb.Append(">\n");
        sb.Append("<div class='qbGraphCanvasCard'>");
        sb.Append("<div class=\"qbGraphViewportBar\"><div class=\"qbGraphViewportContext qbGraphSelectionContext\"><span>Selected quest</span><strong data-qb-graph-selection-label=\"1\">")
            .Append(html(firstNode?.Title ?? "None"))
            .Append("</strong></div></div>");
        sb.Append("<p class='qbVisuallyHidden' id='qbGraphKeyboardHelp'>Use the mouse wheel or plus and minus keys to zoom. Drag the canvas or use arrow keys to pan. Press question mark for all shortcuts.</p>");
        sb.Append("<div class='graphwrap' id='qbQuestGraphViewport' role='application' tabindex='0' aria-label='Interactive quest dependency graph' aria-describedby='qbGraphKeyboardHelp' aria-keyshortcuts='+ - 0 F C ? ArrowLeft ArrowRight ArrowUp ArrowDown PageUp PageDown'>");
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
                .Append("' tabindex='0' role='button' aria-keyshortcuts='Enter Space ArrowLeft ArrowRight ArrowUp ArrowDown Home End'>");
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
        sb.Append("<dialog class='qbGraphDialog' id='qbGraphDialog' data-qb-graph-dialog='1' aria-labelledby='qbGraphDialogTitle'>");
        sb.Append("<div class='qbGraphDialogSurface'><div class='qbGraphDialogHeader'><h2 id='qbGraphDialogTitle'>Quest details</h2>");
        sb.Append("<button type='button' class='qbGraphDialogClose' data-qb-graph-dialog-close='1' aria-label='Close quest details' aria-keyshortcuts='Escape'>&times;</button></div>");
        sb.Append("<div class='qbQuestPaneInfo qbGraphDialogContent'><div class='qbQuestPaneInfoInner'>");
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

        sb.Append("</div></div></div></dialog>");
        sb.Append("<dialog class='qbGraphShortcutDialog' id='qbGraphShortcutsDialog' data-qb-graph-shortcuts-dialog='1' aria-labelledby='qbGraphShortcutsTitle'>");
        sb.Append("<div class='qbGraphDialogSurface'><div class='qbGraphDialogHeader'><h2 id='qbGraphShortcutsTitle'>Quest tree shortcuts</h2>");
        sb.Append("<button type='button' class='qbGraphDialogClose' data-qb-graph-shortcuts-close='1' aria-label='Close keyboard shortcuts' aria-keyshortcuts='Escape'>&times;</button></div>");
        sb.Append("<dl class='qbGraphShortcutList'>");
        sb.Append("<div><dt><kbd>Enter</kbd> / <kbd>Space</kbd></dt><dd>Open focused quest details</dd></div>");
        sb.Append("<div><dt><kbd>Esc</kbd></dt><dd>Close a popup</dd></div>");
        sb.Append("<div><dt><kbd>Arrow keys</kbd></dt><dd>Move between quests, or pan when the canvas is focused</dd></div>");
        sb.Append("<div><dt><kbd>Page Up</kbd> / <kbd>Page Down</kbd></dt><dd>Pan by one viewport</dd></div>");
        sb.Append("<div><dt><kbd>+</kbd> / <kbd>&minus;</kbd></dt><dd>Zoom in or out</dd></div>");
        sb.Append("<div><dt><kbd>0</kbd></dt><dd>Reset to 100%</dd></div>");
        sb.Append("<div><dt><kbd>F</kbd></dt><dd>Fit the graph to the viewport</dd></div>");
        sb.Append("<div><dt><kbd>C</kbd></dt><dd>Center the selected quest</dd></div>");
        sb.Append("<div><dt><kbd>Home</kbd> / <kbd>End</kbd></dt><dd>Move to the first or last visible quest</dd></div>");
        sb.Append("<div><dt><kbd>?</kbd></dt><dd>Open this shortcut reference</dd></div>");
        sb.Append("</dl></div></dialog></div></section>");
        AppendClientScript(sb);
    }

    private static void AppendClientScript(StringBuilder sb)
    {
        QuestBoardInlineAssetRenderer.AppendScriptReference(sb, "/questboard/js/graph.js");
    }
}
