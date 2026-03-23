using System;
using System.Globalization;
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

        Render(sb, ctx.Snapshot, ctx.Html);
    }

    internal static void Render(StringBuilder sb, QuestTreeIndexResponseDto snapshot)
        => Render(sb, snapshot, static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v));

    internal static void Render(StringBuilder sb, QuestTreeIndexResponseDto snapshot, Func<string?, string> html)
    {
        var model = Builder.Build(snapshot);

        sb.Append("<div class=\"graphnote\">Global quest graph across all traders. Scroll <span class=\"mono\">right</span> for other traders; scroll <span class=\"mono\">down</span> for progression depth.</div>");
        sb.Append("<div class=\"graphcontrols\">");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCollectorEdges\" /> Collector connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleNetworkProviderEdges\" checked=\"checked\" /> Network Provider Pt.1 connections</label>");
        sb.Append("<label><input type=\"checkbox\" id=\"qbToggleCrossTraderEdges\" /> Hide cross-trader connections</label>");
        sb.Append("</div><div class=\"graphwrap\">");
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
            sb.Append("\" marker-end=\"url(#arrow)\" d=\"M ")
                .Append(edge.X1).Append(' ').Append(edge.Y1)
                .Append(" C ")
                .Append(edge.C1X).Append(' ').Append(edge.C1Y)
                .Append(", ")
                .Append(edge.C2X).Append(' ').Append(edge.C2Y)
                .Append(", ")
                .Append(edge.X2).Append(' ').Append(edge.Y2)
                .Append("\" />");
        }

        foreach (var node in model.Nodes)
        {
            sb.Append("<g class=\"graphnodewrap");
            if (node.IsCollector)
            {
                sb.Append(" collector");
            }

            sb.Append("\" data-questid=\"").Append(html(node.QuestId)).Append("\">");
            sb.Append("<rect class=\"graphnode\" x=\"").Append(node.X).Append("\" y=\"").Append(node.Y).Append("\" width=\"")
                .Append(node.Width).Append("\" height=\"").Append(node.Height).Append("\" rx=\"10\" ry=\"10\" />");
            sb.Append("<text class=\"graphlabel\" x=\"").Append(node.X + 10).Append("\" y=\"").Append(node.Y + 22).Append("\">")
                .Append(html(node.Title)).Append("</text>");
            sb.Append("<text class=\"graphmeta\" x=\"").Append(node.X + 10).Append("\" y=\"").Append(node.Y + 40).Append("\">")
                .Append(html(node.Meta)).Append("</text>");
            sb.Append("<g class=\"graphStatusBadge is-status-inactive\" data-quest-id=\"").Append(html(node.QuestId)).Append("\" transform=\"translate(")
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

        sb.Append("</svg>");
        AppendOverlayChrome(sb);
        AppendClientScript(sb, model);
        sb.Append("</div>");
    }

    private static void AppendOverlayChrome(StringBuilder sb)
    {
        sb.Append("<style>");
        sb.Append(".graphnodewrap{cursor:pointer}.graphnodewrap:hover .graphnode{filter:brightness(1.03)}.graphnodewrap.selected .graphnode{stroke-width:3px}.graphnodewrap.collector .graphnode{stroke-dasharray:6 4}");
        sb.Append(".qbOverlay{position:fixed;inset:0;display:none;align-items:center;justify-content:center;background:rgba(0,0,0,0.55);z-index:9999}.qbOverlayCard{background:#111;border:1px solid #333;border-radius:12px;max-width:1280px;width:96vw;max-height:86vh;overflow:auto;padding:16px;box-shadow:0 10px 30px rgba(0,0,0,0.6)}");
        sb.Append(".qbOverlayHdr{display:flex;align-items:flex-start;justify-content:space-between;gap:12px}.qbOverlayTitleRow{display:flex;align-items:center;gap:8px;flex-wrap:wrap}.qbOverlayTitle{font-size:18px;font-weight:700}.qbOverlaySub{opacity:0.8;font-size:12px;margin-top:2px}.qbOverlayClose{border:1px solid #444;background:#1a1a1a;color:#ddd;border-radius:8px;padding:6px 10px;cursor:pointer}");
        sb.Append(".qbOverlayCols{display:grid;grid-template-columns:1fr 1fr 1fr 2fr;gap:16px;margin-top:14px}.qbOverlayCols.hasFail{grid-template-columns:1fr 1fr 1fr 1fr 2fr}.qbOverlayColTitle{font-size:13px;font-weight:700;margin:0 0 8px 0;opacity:0.9}.qbReqList{list-style:none;padding:0;margin:0;display:flex;flex-direction:column;gap:6px}.qbReqItem{display:flex;align-items:baseline;gap:10px;padding:6px 8px;border:1px solid #2a2a2a;border-radius:8px;background:#151515}.qbReqGlyph{display:inline-block;width:18px;text-align:center;font-weight:700}.qbObjMap{display:inline-block;padding:2px 6px;border:1px solid #2f2f2f;border-radius:999px;background:#0f0f0f;font-size:11px;opacity:0.95}.mono{font-family:ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, \"Liberation Mono\", \"Courier New\", monospace;font-size:11px;opacity:0.75}@media (max-width: 760px){.qbOverlayCols{grid-template-columns:1fr}}");
        sb.Append("</style>");
        sb.Append("<div id=\"qbGraphOverlay\" class=\"qbOverlay\"><div class=\"qbOverlayCard\"><div class=\"qbOverlayHdr\"><div><div class=\"qbOverlayTitleRow\"><div id=\"qbOverlayTitle\" class=\"qbOverlayTitle\"></div><span id=\"qbOverlayEventBadge\" class=\"qbEventTag\" style=\"display:none\">Event</span></div><div id=\"qbOverlayDelay\" class=\"qbOverlaySub\"></div><div id=\"qbOverlaySub\" class=\"qbOverlaySub\"></div></div><button id=\"qbOverlayClose\" class=\"qbOverlayClose\" type=\"button\">Close</button></div>");
        sb.Append("<div id=\"qbGraphOverlayCols\" class=\"qbOverlayCols\"><div><div class=\"qbOverlayColTitle\">Prerequisites</div><ul id=\"qbPrereqList\" class=\"qbReqList\"></ul></div><div><div class=\"qbOverlayColTitle\">Unlocks</div><ul id=\"qbDependentList\" class=\"qbReqList\"></ul></div><div><div class=\"qbOverlayColTitle\">Rewards</div><ul id=\"qbRewardsList\" class=\"qbReqList\"></ul></div><div id=\"qbGraphFailCol\" style=\"display:none\"><div class=\"qbOverlayColTitle\">Fail Conditions</div><ul id=\"qbGraphFailList\" class=\"qbReqList\"></ul></div><div><div class=\"qbOverlayColTitle\">Objectives</div><ul id=\"qbObjectiveList\" class=\"qbReqList\"></ul></div></div></div></div>");
    }

    private static void AppendClientScript(StringBuilder sb, QuestBoardGlobalGraphRenderModel model)
    {
        sb.Append("<script>(function(){");
        sb.Append("var COLLECTOR='").Append(QuestBoardViewModelShared.JsString(QuestBoardGlobalGraphViewModelBuilder.CollectorQuestId)).Append("';");
        sb.Append("var NETPROV='").Append(QuestBoardViewModelShared.JsString(QuestBoardGlobalGraphViewModelBuilder.NetworkProviderPart1QuestId)).Append("';");
        sb.Append("function pkey(id){return 'qb:cb:'+id;}function restoreCb(id){var el=document.getElementById(id); if(!el) return null; var v=null; try{v=sessionStorage.getItem(pkey(id));}catch(e){} if(v==='1') el.checked=true; else if(v==='0') el.checked=false; return el;}function bindPersist(id,fn){var el=restoreCb(id); if(!el) return; el.addEventListener('change',function(){ try{sessionStorage.setItem(pkey(id), el.checked?'1':'0');}catch(e){} if(fn) fn(); });}");
        sb.Append("function applyEdgeToggles(){var tCollector=document.getElementById('qbToggleCollectorEdges');var tNetprov=document.getElementById('qbToggleNetworkProviderEdges');var tCross=document.getElementById('qbToggleCrossTraderEdges');var showCollector=tCollector?!!tCollector.checked:false;var showNetprov=tNetprov?!!tNetprov.checked:true;var hideCross=tCross?!!tCross.checked:false;var edges=document.querySelectorAll('.graphsvg .graphedge');for(var i=0;i<edges.length;i++){var e=edges[i];var hide=false;if(hideCross && e.classList.contains('edge-cross')) hide=true;if(!showCollector && e.classList.contains('edge-collector') && !e.classList.contains('edge-collector-owner')) hide=true;if(!showNetprov && e.classList.contains('edge-netprov') && !e.classList.contains('edge-netprov-owner')) hide=true;e.style.display = hide ? 'none' : '';}}");
        sb.Append("var metaById={");
        foreach (var meta in model.Metadata)
        {
            sb.Append("'").Append(QuestBoardViewModelShared.JsString(meta.QuestId)).Append("':{");
            sb.Append("t:'").Append(QuestBoardViewModelShared.JsString(meta.Title)).Append("',");
            sb.Append("a:'").Append(QuestBoardViewModelShared.JsString(meta.StartDelay)).Append("',");
            sb.Append("e:").Append(meta.IsEventQuest ? "1" : "0").Append(',');
            sb.Append("r:[");
            for (var i = 0; i < meta.Rewards.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var reward = meta.Rewards[i];
                sb.Append("{t:'").Append(QuestBoardViewModelShared.JsString(reward.Type)).Append("',l:'").Append(QuestBoardViewModelShared.JsString(reward.Label)).Append("',a:")
                    .Append(reward.Amount.HasValue ? reward.Amount.Value.ToString(CultureInfo.InvariantCulture) : "null")
                    .Append('}');
            }

            sb.Append("],o:[");
            for (var i = 0; i < meta.Objectives.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var objective = meta.Objectives[i];
                sb.Append("{n:'").Append(QuestBoardViewModelShared.JsString(objective.Number)).Append("',m:'").Append(QuestBoardViewModelShared.JsString(objective.MapName)).Append("',k:'")
                    .Append(QuestBoardViewModelShared.JsString(objective.QuestType)).Append("',d:'").Append(QuestBoardViewModelShared.JsString(objective.Description)).Append("',s:'")
                    .Append(QuestBoardViewModelShared.JsString(objective.CompletionState)).Append("'}");
            }

            sb.Append("],f:[");
            for (var i = 0; i < meta.FailObjectives.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var objective = meta.FailObjectives[i];
                sb.Append("{n:'',m:'").Append(QuestBoardViewModelShared.JsString(objective.MapName)).Append("',k:'").Append(QuestBoardViewModelShared.JsString(objective.QuestType))
                    .Append("',d:'").Append(QuestBoardViewModelShared.JsString(objective.Description)).Append("',s:'").Append(QuestBoardViewModelShared.JsString(objective.CompletionState)).Append("'}");
            }

            sb.Append("],p:[");
            for (var i = 0; i < meta.Prerequisites.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('\'').Append(QuestBoardViewModelShared.JsString(meta.Prerequisites[i])).Append('\'');
            }

            sb.Append("],d:[");
            for (var i = 0; i < meta.Dependents.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('\'').Append(QuestBoardViewModelShared.JsString(meta.Dependents[i])).Append('\'');
            }

            sb.Append("]},");
        }
        sb.Append("};var statusById={};bindPersist('qbToggleCollectorEdges',applyEdgeToggles);bindPersist('qbToggleNetworkProviderEdges',applyEdgeToggles);bindPersist('qbToggleCrossTraderEdges',applyEdgeToggles);applyEdgeToggles();");
        QuestDetailsOverlayShared.AppendSharedClientRenderers(sb, includeStatusGlyph: true);
        sb.Append("var overlay=document.getElementById('qbGraphOverlay');var colsEl=document.getElementById('qbGraphOverlayCols');var titleEl=document.getElementById('qbOverlayTitle');var eventBadgeEl=document.getElementById('qbOverlayEventBadge');var delayEl=document.getElementById('qbOverlayDelay');var subEl=document.getElementById('qbOverlaySub');var preEl=document.getElementById('qbPrereqList');var depEl=document.getElementById('qbDependentList');var rewEl=document.getElementById('qbRewardsList');var failCol=document.getElementById('qbGraphFailCol');var failEl=document.getElementById('qbGraphFailList');var objEl=document.getElementById('qbObjectiveList');var closeBtn=document.getElementById('qbOverlayClose');var selected=null;");
        sb.Append("function clearSelected(){if(selected){selected.classList.remove('selected');selected=null;}}function close(){overlay.style.display='none';if(eventBadgeEl){eventBadgeEl.style.display='none';}if(colsEl){colsEl.classList.remove('hasFail');}if(failCol){failCol.style.display='none';}preEl.innerHTML='';depEl.innerHTML='';if(failEl){failEl.innerHTML='';}objEl.innerHTML='';clearSelected();}");
        sb.Append("function openQuest(qid, node){var m=metaById[qid];if(!m){return;} titleEl.textContent=m.t; if(eventBadgeEl){eventBadgeEl.style.display=m.e?'inline-block':'none';} delayEl.textContent=(m.a?('Start Delay: '+m.a):''); subEl.textContent=(qid===COLLECTOR ? 'Collector (connections can be toggled above)' : (qid===NETPROV ? 'Network Provider Pt.1 (connections can be toggled above)' : '')); qbRenderList(preEl, m.p||[], metaById, statusById); qbRenderList(depEl, m.d||[], metaById, statusById); qbRenderRewards(rewEl, m.r||[]); var hasFail=!!(m.f&&m.f.length); if(failCol&&failEl&&colsEl){failCol.style.display=hasFail?'block':'none'; if(hasFail){colsEl.classList.add('hasFail'); qbRenderFailObjectives(failEl, m.f||[]);} else {colsEl.classList.remove('hasFail'); failEl.innerHTML='';}} qbRenderObjectives(objEl, m.o||[]); overlay.style.display='flex'; clearSelected(); selected=node; if(selected){selected.classList.add('selected');}}");
        sb.Append("if(closeBtn){closeBtn.addEventListener('click',close);}overlay.addEventListener('click',function(e){if(e.target===overlay)close();});document.addEventListener('keydown',function(e){if(e.key==='Escape')close();});var svg=document.querySelector('svg.graphsvg');if(svg){svg.addEventListener('click',function(e){var el=e.target;while(el && el!==svg){if(el.dataset && el.dataset.questid){break;} el=el.parentNode;} if(!el || !el.dataset || !el.dataset.questid){return;} openQuest(el.dataset.questid, el);});}})();</script>");
    }
}
