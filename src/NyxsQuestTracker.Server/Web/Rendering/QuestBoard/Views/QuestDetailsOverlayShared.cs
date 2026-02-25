using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestDetailsOverlayShared
{
    internal static void AppendSharedClientRenderers(StringBuilder sb, bool includeStatusGlyph)
    {
        sb.Append("function escHtml(v){return (v||'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/\\\"/g,'&quot;').replace(/'/g,'&#39;');}");

        if (includeStatusGlyph)
        {
            sb.Append("function qbGlyph(s){if(s==='completed')return '\\u2713';if(s==='in_progress')return '~';return 'X';}");
            sb.Append("function qbRenderList(el, ids, metaById, statusById){var html=''; if(!ids||!ids.length){el.innerHTML='<li class=qbReqItem><span class=qbReqGlyph>·</span><span class=mono>(None)</span></li>';return;} for(var i=0;i<ids.length;i++){var id=ids[i];var m=metaById[id];var t=m?m.t:'(Unknown quest)'; var st=(statusById&&statusById[id])||'not_started'; html += '<li class=qbReqItem><span class=qbReqGlyph>'+qbGlyph(st)+'</span>'+escHtml(t)+'</li>';} el.innerHTML=html;}");
        }
        else
        {
            sb.Append("function qbRenderList(el, ids, metaById){var html=''; if(!ids||!ids.length){el.innerHTML='<li class=qbReqItem><span class=qbReqGlyph>·</span><span class=mono>(None)</span></li>';return;} for(var i=0;i<ids.length;i++){var id=ids[i];var m=metaById[id];var t=m?m.t:'(Unknown quest)'; html += '<li class=qbReqItem><span class=qbReqGlyph>·</span>'+escHtml(t)+'</li>';} el.innerHTML=html;}");
        }

        // For objectives that resolve to multiple maps, keep the full list in the data model
        // but badge the objective as "Multiple Maps" in the overlay.
        sb.Append("function qbBadgeMapLabel(map){return (map&&map.indexOf('\\n')>=0)?'Multiple Maps':(map||'');}");
        sb.Append("function qbRenderObjectives(el, objs){var html=''; if(!objs||!objs.length){el.innerHTML='<li class=qbReqItem><span class=qbReqGlyph>·</span><span class=mono>(No objectives)</span></li>';return;} for(var i=0;i<objs.length;i++){var o=objs[i]||{}; var map=o.m||''; var kind=o.k||''; var desc=o.d||'(No description)'; var num=o.n||''; var numHtml=num?('<span class=qbObjMap>'+escHtml(num)+'.</span>'):''; var badge=qbBadgeMapLabel(map); html += '<li class=qbReqItem><span class=qbReqGlyph>·</span>'+numHtml+'<span class=qbObjMap>'+escHtml(badge)+'</span><span>'+escHtml(kind)+'</span><span class=mono>'+escHtml(desc)+'</span></li>'; } el.innerHTML=html;}");
        sb.Append("function qbRenderFailObjectives(el, objs){var html=''; if(!objs||!objs.length){el.innerHTML='<li class=qbReqItem><span class=qbReqGlyph>·</span><span class=mono>(None)</span></li>';return;} for(var i=0;i<objs.length;i++){var o=objs[i]||{}; var map=o.m||''; var kind=o.k||''; var desc=o.d||'(No description)'; var num=o.n||''; var numHtml=num?('<span class=qbObjMap>'+escHtml(num)+'.</span>'):''; var mapHtml=''; if(kind!=='Quest'){var badge=qbBadgeMapLabel(map); mapHtml='<span class=qbObjMap>'+escHtml(badge)+'</span>';} html += '<li class=qbReqItem><span class=qbReqGlyph>·</span>'+numHtml+mapHtml+'<span>'+escHtml(kind)+'</span><span class=mono>'+escHtml(desc)+'</span></li>'; } el.innerHTML=html;}");
        sb.Append("function qbRenderRewards(el, rewards){var html=''; if(!rewards||!rewards.length){el.innerHTML='<li class=qbReqItem><span class=qbReqGlyph>·</span><span class=mono>(None)</span></li>';return;} for(var i=0;i<rewards.length;i++){var r=rewards[i]||{}; var t=r.t||''; var l=r.l||''; var a=(r.a===0||r.a)?(''+r.a):''; var typeBadge=t?('<span class=qbObjMap>'+escHtml(t)+'</span>'):''; var amtHtml=a?('<span class=mono>'+escHtml(a)+'</span>'):''; html += '<li class=qbReqItem><span class=qbReqGlyph>·</span>'+typeBadge+'<span>'+escHtml(l)+'</span>'+amtHtml+'</li>'; } el.innerHTML=html;}");

    }

    internal static void AppendFailConditionsColumn(StringBuilder sb, string columnId, string listId)
    {
        sb.Append("<div id=\"").Append(columnId).Append("\" style=\"display:none\"><div class=\"qbOverlayColTitle\">Fail Conditions</div><ul id=\"").Append(listId).Append("\" class=\"qbReqList\"></ul></div>");
    }


    internal static void AppendRewardsColumn(StringBuilder sb, string listId)
    {
        sb.Append("<div><div class=\"qbOverlayColTitle\">Rewards</div><ul id=\"").Append(listId).Append("\" class=\"qbReqList\"></ul></div>");
    }
}
