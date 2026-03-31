using System;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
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

        sb.Append("<div class=\"graphnote\">Global quest graph across all traders. Scroll <span class=\"mono\">right</span> for other traders; scroll <span class=\"mono\">down</span> for progression depth.</div>");
        sb.Append("<div class=\"graphcontrols\">");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCollectorEdges\" /> Collector connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleNetworkProviderEdges\" checked=\"checked\" /> Network Provider Pt.1 connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCrossTraderEdges\" /> Hide cross-trader connections</label>");
        sb.Append("<button type=\"button\" class=\"secondary qbGraphInspectorToggle\" data-qb-graph-inspector-toggle=\"1\" aria-expanded=\"true\">Hide details</button>");
        sb.Append("</div>");

        sb.Append("<div class=\"qbTraderNav\" data-qb-trader-nav=\"1\" aria-label=\"Trader navigation\">");
        sb.Append("<div class=\"qbTraderNavLeading\">");
        sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton\" data-qb-trader-nav-prev=\"1\">Previous</button>");
        sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton\" data-qb-trader-nav-next=\"1\">Next</button>");
        sb.Append("<span class=\"qbTraderNavDivider\" aria-hidden=\"true\">|</span>");
        sb.Append("</div>");
        sb.Append("<div class=\"qbTraderNavListWrap\">");
        sb.Append("<div class=\"qbTraderNavList\" role=\"tablist\" aria-label=\"Trader list\">");
        for (var i = 0; i < model.Lanes.Count; i++)
        {
            var lane = model.Lanes[i];
            sb.Append("<button type=\"button\" class=\"secondary qbTraderNavButton qbTraderNavJump\" role=\"tab\" aria-selected=\"false\" tabindex=\"-1\" data-qb-trader-nav-target=\"")
                .Append(html(lane.TraderSlug))
                .Append("\" data-qb-trader-center=\"")
                .Append(lane.CenterRailX)
                .Append("\">")
                .Append(html(lane.Label))
                .Append("</button>");
        }
        sb.Append("</div>");
        sb.Append("</div>");
        sb.Append("</div>");

        sb.Append("<div class='qbGraphPane' data-qb-quest-pane='1'");
        if (!string.IsNullOrWhiteSpace(model.InitialPaneKey))
        {
            sb.Append(" data-qb-active-pane-key='").Append(html(model.InitialPaneKey)).Append("'");
        }

        sb.Append(">\n");
        sb.Append("<div class='qbGraphCanvasCard'><div class='graphwrap'>");
        sb.Append("<svg class=\"graphsvg\" xmlns=\"http://www.w3.org/2000/svg\" width=\"")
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
            sb.Append("<text class=\"graphtrader\" x=\"")
                .Append(lane.HeaderX)
                .Append("\" y=\"28\">")
                .Append(html(lane.Label))
                .Append("</text>");
            sb.Append("<line class=\"graphcenterrail trader-")
                .Append(html(lane.TraderSlug))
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
                .Append("\" x1=\"")
                .Append(divider.LeftX)
                .Append("\" y1=\"40\" x2=\"")
                .Append(divider.LeftX)
                .Append("\" y2=\"")
                .Append(divider.BottomY)
                .Append("\" />");
            sb.Append("<line class=\"graphdivider trader-")
                .Append(html(divider.RightTraderSlug))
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
            sb.Append("\" marker-end=\"url(#arrow)\" d=\"")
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

            sb.Append("' data-qb-quest-row='1' data-qb-pane-key='")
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
        sb.Append("<div class='qbQuestPaneInfo qbGraphInspector'><div class='qbQuestPaneInfoInner'>");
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

        sb.Append("</div></div></div>");
        AppendClientScript(sb);
    }

    private static void AppendClientScript(StringBuilder sb)
    {
        sb.Append("<script>(function(){");
        sb.Append("function pkey(id){return 'qb:cb:'+id;}function restoreCb(id){var el=document.getElementById(id); if(!el) return null; var v=null; try{v=sessionStorage.getItem(pkey(id));}catch(e){} if(v==='1') el.checked=true; else if(v==='0') el.checked=false; return el;}function bindPersist(id,fn){var el=restoreCb(id); if(!el) return; el.addEventListener('change',function(){ try{sessionStorage.setItem(pkey(id), el.checked?'1':'0');}catch(e){} if(fn) fn(); });}");
        sb.Append("function readFlag(key){try{return sessionStorage.getItem(pkey(key))==='1';}catch(e){return false;}}function writeFlag(key,value){try{sessionStorage.setItem(pkey(key), value?'1':'0');}catch(e){}}");
        sb.Append("function applyEdgeToggles(){var tCollector=document.getElementById('qbToggleCollectorEdges');var tNetprov=document.getElementById('qbToggleNetworkProviderEdges');var tCross=document.getElementById('qbToggleCrossTraderEdges');var showCollector=tCollector?!!tCollector.checked:false;var showNetprov=tNetprov?!!tNetprov.checked:true;var hideCross=tCross?!!tCross.checked:false;var edges=document.querySelectorAll('.graphsvg .graphedge');for(var i=0;i<edges.length;i++){var e=edges[i];var hide=false;if(hideCross && e.classList.contains('edge-cross')) hide=true;if(!showCollector && e.classList.contains('edge-collector') && !e.classList.contains('edge-collector-owner')) hide=true;if(!showNetprov && e.classList.contains('edge-netprov') && !e.classList.contains('edge-netprov-owner')) hide=true;e.style.display = hide ? 'none' : '';}}");
        sb.Append("function updateInspectorButton(btn,collapsed){if(!btn) return;btn.textContent=collapsed?'Show details':'Hide details';btn.setAttribute('aria-expanded',collapsed?'false':'true');}");
        sb.Append("function applyInspectorCollapsed(){var panes=document.querySelectorAll('.qbGraphPane');for(var i=0;i<panes.length;i++){var pane=panes[i];var collapsed=readFlag('qbGraphInspectorCollapsed');pane.classList.toggle('qbGraphPaneCollapsed',collapsed);var btn=pane.parentNode?pane.parentNode.querySelector('[data-qb-graph-inspector-toggle]'):null;updateInspectorButton(btn,collapsed);}}");
        sb.Append("function bindInspectorToggle(){var buttons=document.querySelectorAll('[data-qb-graph-inspector-toggle]');for(var i=0;i<buttons.length;i++){buttons[i].addEventListener('click',function(){var collapsed=!readFlag('qbGraphInspectorCollapsed');writeFlag('qbGraphInspectorCollapsed',collapsed);applyInspectorCollapsed();});}applyInspectorCollapsed();}");
        sb.Append("function clamp(v,min,max){return Math.max(min,Math.min(max,v));}");
        sb.Append("function syncTraderNav(nav,scroller,buttons,prevBtn,nextBtn){if(!nav||!scroller||!buttons.length) return;var viewportCenter=scroller.scrollLeft+(scroller.clientWidth/2);var activeIndex=0;var bestDistance=Infinity;for(var i=0;i<buttons.length;i++){var center=parseFloat(buttons[i].getAttribute('data-qb-trader-center')||'0');var distance=Math.abs(center-viewportCenter);if(distance<bestDistance){bestDistance=distance;activeIndex=i;}}for(var j=0;j<buttons.length;j++){var active=j===activeIndex;buttons[j].classList.toggle('is-active',active);buttons[j].setAttribute('aria-selected',active?'true':'false');buttons[j].setAttribute('tabindex',active?'0':'-1');}if(prevBtn){prevBtn.disabled=activeIndex<=0;}if(nextBtn){nextBtn.disabled=activeIndex>=buttons.length-1;}nav.setAttribute('data-qb-active-trader-index',String(activeIndex));buttons[activeIndex].scrollIntoView({block:'nearest',inline:'nearest'});}");
        sb.Append("function scrollToTrader(scroller,button){if(!scroller||!button) return;var center=parseFloat(button.getAttribute('data-qb-trader-center')||'0');var target=clamp(center-(scroller.clientWidth/2),0,Math.max(0,scroller.scrollWidth-scroller.clientWidth));scroller.scrollTo({left:target,behavior:'smooth'});}");
        sb.Append("function bindTraderNavigation(){var navs=document.querySelectorAll('[data-qb-trader-nav]');for(var i=0;i<navs.length;i++){(function(nav){var pane=nav.nextElementSibling;var scroller=pane?pane.querySelector('.graphwrap'):null;var buttons=Array.prototype.slice.call(nav.querySelectorAll('[data-qb-trader-nav-target]'));if(!scroller||!buttons.length) return;var prevBtn=nav.querySelector('[data-qb-trader-nav-prev]');var nextBtn=nav.querySelector('[data-qb-trader-nav-next]');var rafToken=0;function requestSync(){if(rafToken) return;rafToken=window.requestAnimationFrame(function(){rafToken=0;syncTraderNav(nav,scroller,buttons,prevBtn,nextBtn);});}function focusTrader(index){var clamped=Math.max(0,Math.min(buttons.length-1,index));var button=buttons[clamped];if(!button) return;button.focus();scrollToTrader(scroller,button);}for(var j=0;j<buttons.length;j++){buttons[j].addEventListener('click',function(){scrollToTrader(scroller,this);});buttons[j].addEventListener('keydown',function(event){var currentIndex=buttons.indexOf(this);if(currentIndex<0) return;var targetIndex=currentIndex;switch(event.key){case 'ArrowLeft':targetIndex=currentIndex-1;break;case 'ArrowRight':targetIndex=currentIndex+1;break;case 'Home':targetIndex=0;break;case 'End':targetIndex=buttons.length-1;break;default:return;}event.preventDefault();focusTrader(targetIndex);});}if(prevBtn){prevBtn.addEventListener('click',function(){var activeIndex=parseInt(nav.getAttribute('data-qb-active-trader-index')||'0',10);focusTrader(activeIndex-1);});}if(nextBtn){nextBtn.addEventListener('click',function(){var activeIndex=parseInt(nav.getAttribute('data-qb-active-trader-index')||'0',10);focusTrader(activeIndex+1);});}scroller.addEventListener('scroll',requestSync,{passive:true});window.addEventListener('resize',requestSync);requestSync();})(navs[i]);}}");
        sb.Append("bindPersist('qbToggleCollectorEdges',applyEdgeToggles);bindPersist('qbToggleNetworkProviderEdges',applyEdgeToggles);bindPersist('qbToggleCrossTraderEdges',applyEdgeToggles);applyEdgeToggles();bindInspectorToggle();bindTraderNavigation();");
        sb.Append("}());</script>");
    }
}
