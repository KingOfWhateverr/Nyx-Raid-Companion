using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByTraderViewRenderer
{
    private static string JsString(string? s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return string.Empty;
        }

        var b = new StringBuilder(s.Length + 8);
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '\\': b.Append("\\\\"); break;
                case '\'': b.Append("\\'"); break;
                case '\r': b.Append("\\r"); break;
                case '\n': b.Append("\\n"); break;
                case '\t': b.Append("\\t"); break;
                case '<': b.Append("\\x3C"); break;
                case '>': b.Append("\\x3E"); break;
                default:
                    b.Append(ch < 32 ? ' ' : ch);
                    break;
            }
        }

        return b.ToString();
    }
    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.Html, ctx.MapDisplayName);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(
            sb,
            rows,
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            QuestBoardRenderHelpers.MapDisplayName);

    private static void RenderCore(
        StringBuilder sb,
        IReadOnlyList<Row> rows,
        Func<string?, string> html,
        Func<string, string> mapDisplayName)
    {
            // Build quest-level metadata once so we can show a quest-info overlay when clicking quest titles.
            var questById = rows
                .Where(r => r.Quest?.QuestId is not null)
                .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .Where(g => !string.IsNullOrWhiteSpace(g.Key))
                .Select(g => g.First().Quest)
                .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

            var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in questById.Keys)
            {
                dependentsByQuestId[id] = new List<string>();
            }

            foreach (var q in questById.Values)
            {
                foreach (var p in q.PrerequisiteQuestIds ?? Array.Empty<string>())
                {
                    if (!questById.ContainsKey(p))
                    {
                        continue;
                    }

                    dependentsByQuestId[p].Add(q.QuestId);
                }
            }

            var orderedRows = rows.OrderBy(r => r.Order).ToList();
            var questOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var order = 0;
            foreach (var r in orderedRows)
            {
                var id = r.Quest.QuestId ?? string.Empty;
                if (id.Length == 0)
                {
                    continue;
                }

                if (!questOrder.ContainsKey(id))
                {
                    questOrder[id] = order++;
                }
            }

            var questGroups = orderedRows
                .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => questOrder.TryGetValue(g.Key, out var i) ? i : int.MaxValue)
                .ToList();

                        sb.Append("<div class='qbQuestPane' data-qb-quest-pane='1'>");
            sb.Append("<div class='qbQuestPaneList'>");
            sb.Append("<div class='qbQuestPaneListHeader'>Quests</div>");
            sb.Append("<div class='qbQuestPaneRows'>");

            var questIndex = 0;
            foreach (var qg in questGroups)
            {
                var first = qg.FirstOrDefault();
                var questId = first?.Quest.QuestId ?? string.Empty;
                var questTitle = first?.Quest.Title ?? "(Unknown quest)";
                var minLevel = first?.Quest.MinLevel;
                var side = first?.Quest.RequiredSide;
                var traderName = first?.Trader.Name ?? "(Unknown trader)";
                var objectiveRows = qg.OrderBy(r => r.Order).ToList();
                var questMapName = QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName);

                sb.Append("<div class='qbQuestPaneRow")
                  .Append(questIndex == 0 ? " active" : string.Empty)
                  .Append("' data-qb-quest-row='1' data-quest-id='")
                  .Append(html(questId))
                  .Append("' role='button' tabindex='0'>");
                sb.Append("<div class='qbQuestPaneRowTop'>");
                sb.Append("<div class='qbQuestPaneRowMain'>");
                sb.Append("<div class='qbQuestPaneRowTitle'>");
                sb.Append("<button type='button' class='qbQuestLink' data-quest-id='")
                  .Append(html(questId))
                  .Append("'>")
                  .Append(html(questTitle))
                  .Append("</button>");

                if (QuestBoardRenderHelpers.IsEventQuest(questId))
                {
                    sb.Append(" <span class='qbEventTag'>Event</span>");
                }

                if (!string.IsNullOrWhiteSpace(side) && !string.Equals(side, "any", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" <span class='badge'>").Append(html(side.ToUpperInvariant())).Append("</span>");
                }
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneRowMeta'>");
                sb.Append("<div class='qbQuestPaneRowMetaTop'>");
                sb.Append("<span class='qbQuestPaneMetaTrader'>").Append(html(traderName)).Append("</span>");
                sb.Append("<span class='qbQuestPaneMetaLevel'>")
                  .Append(minLevel.HasValue ? $"Min Lv {minLevel.Value}+" : "Min Lv —")
                  .Append("</span>");
                sb.Append("<span class='qbQuestPaneMetaObjectives' aria-label='Objective status'>");
                foreach (var objectiveRow in objectiveRows)
                {
                    var objectiveId = objectiveRow.Objective.ObjectiveId ?? string.Empty;
                    sb.Append("<span class='qbObjState qbQuestPaneMetaObjectiveState'");
                    if (!string.IsNullOrWhiteSpace(objectiveId))
                    {
                        sb.Append(" data-objective-id='").Append(html(objectiveId)).Append("'");
                    }

                    sb.Append(">·</span>");
                }

                sb.Append("</span>");
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneRowMetaBottom'><span class='qbQuestPaneMetaMap'>Map: ").Append(html(questMapName)).Append("</span></div>");
                sb.Append("</div>");
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneRowStatus'><span class='qbQuestStatusBadge qbQuestStatusLabel is-status-inactive' data-quest-id='")
                  .Append(html(questId))
                  .Append("'>Locked</span><span class='qbQuestStatusDot is-status-inactive' data-quest-id='")
                  .Append(html(questId))
                  .Append("'></span></div>");
                sb.Append("</div>");
                sb.Append("</div>");
                questIndex++;
            }

            sb.Append("</div>");
            sb.Append("</div>");
            sb.Append("<div class='qbQuestPaneInfo'><div class='qbQuestPaneInfoInner'>");

            questIndex = 0;
            foreach (var qg in questGroups)
            {
                var first = qg.FirstOrDefault();
                var questId = first?.Quest.QuestId ?? string.Empty;
                var questTitle = first?.Quest.Title ?? "(Unknown quest)";
                var minLevel = first?.Quest.MinLevel;
                var side = first?.Quest.RequiredSide;
                var traderName = first?.Trader.Name ?? "(Unknown trader)";

                sb.Append("<section class='qbQuestPaneDetail")
                  .Append(questIndex == 0 ? " active" : string.Empty)
                  .Append("' data-qb-quest-detail='1' data-qb-quest-row='1' data-quest-id='")
                  .Append(html(questId))
                  .Append("'>");
                sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>")
                  .Append(html(questTitle))
                  .Append("</div></div>");
                sb.Append("<div class='qbQuestPaneDetailMeta'>");
                sb.Append("<span class='qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive' data-quest-id='")
                  .Append(html(questId))
                  .Append("'>Locked</span>");
                sb.Append("<span class='qbQuestPaneDetailTrader'>Trader: ").Append(html(traderName)).Append("</span>");
                sb.Append("<span class='qbQuestPaneDetailLevel'>Level: ")
                  .Append(minLevel.HasValue ? minLevel.Value.ToString() : "—")
                  .Append("+</span>");
                sb.Append("<span class='mono qbQuestPaneDetailQuestId qbQuestIdCell'>")
                  .Append(html(questId))
                  .Append("</span>");
                if (QuestBoardRenderHelpers.IsEventQuest(questId))
                {
                    sb.Append("<span class='qbEventTag'>Event</span>");
                }
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneObjectiveList'>");

                foreach (var r in qg.OrderBy(r => r.Order))
                {
                    var mapName = QuestBoardRenderHelpers.GetObjectiveMapLabel(r.Objective.Map, mapDisplayName);
                    var objectiveId = r.Objective.ObjectiveId ?? string.Empty;
                    var conditionId = r.Objective.ConditionId ?? string.Empty;

                    sb.Append("<div class='qbQuestPaneObjective'>");
                    sb.Append("<div class='qbQuestPaneObjectiveLine'>");
                    sb.Append("<span class='qbQuestConditionStatus'><span class='qbObjState' data-objective-id='")
                      .Append(html(objectiveId))
                      .Append("'>·</span></span>");
                    sb.Append("<span class='qbQuestConditionMap'>").Append(html(mapName)).Append("</span>");
                    sb.Append("<span class='qbQuestConditionDesc'>");

                    if (!string.IsNullOrWhiteSpace(r.ObjectiveNumber))
                    {
                        sb.Append("<span class='dim'>")
                          .Append(r.ObjectiveNumber)
                          .Append(".</span> ");
                    }

                    sb.Append(html(r.Objective.ConditionText ?? "(No description)"));
                    if (r.IsOptional)
                    {
                        sb.Append(" <span class='dim'>(Optional)</span>");
                    }

                    if (!string.IsNullOrWhiteSpace(conditionId))
                    {
                        sb.Append(" <span class='mono qbObjectiveIdCell'>").Append(html(conditionId)).Append("</span>");
                    }

                    sb.Append("</span>");
                    sb.Append("</div>");
                    sb.Append("</div>");
                }

                sb.Append("</div>");
                sb.Append("</section>");
                questIndex++;
            }

            sb.Append("</div></div>");
            sb.Append("</div>");

            // Reuse the graph-style quest overlay for quest titles in this view.
            sb.Append("<style>");
            sb.Append(".qbQuestLink{background:transparent;color:inherit;font:inherit;cursor:pointer;text-align:left}");
            sb.Append(".qbQuestLink:hover{text-decoration:underline}");
            sb.Append(".qbOverlay{position:fixed;inset:0;display:none;align-items:center;justify-content:center;background:rgba(0,0,0,0.55);z-index:9999}");
            sb.Append(".qbOverlayCard{background:#111;border:1px solid #333;border-radius:12px;max-width:1480px;width:96vw;max-height:86vh;overflow:auto;padding:16px;box-shadow:0 10px 30px rgba(0,0,0,0.6)}");
            sb.Append(".qbOverlayHdr{display:flex;align-items:flex-start;justify-content:space-between;gap:12px}");
            sb.Append(".qbOverlayTitleRow{display:flex;align-items:center;gap:8px;flex-wrap:wrap}");
            sb.Append(".qbOverlayTitle{font-size:18px;font-weight:700}");
            sb.Append(".qbOverlaySub{opacity:0.8;font-size:12px;margin-top:2px}");
            sb.Append(".qbOverlayClose{border:1px solid #444;background:#1a1a1a;color:#ddd;border-radius:8px;padding:6px 10px;cursor:pointer}");
            sb.Append(".qbOverlayCols{display:grid;grid-template-columns:1fr 1fr 1fr 2fr;gap:16px;margin-top:14px}");
            sb.Append(".qbOverlayCols.hasFail{grid-template-columns:1fr 1fr 1fr 1fr 2fr}");
            sb.Append(".qbOverlayCols.hasFail{grid-template-columns:1fr 1fr 1fr 1fr 2fr}");
            sb.Append(".qbOverlayColTitle{font-size:13px;font-weight:700;margin:0 0 8px 0;opacity:0.9}");
            sb.Append(".qbReqList{list-style:none;padding:0;margin:0;display:flex;flex-direction:column;gap:6px}");
            sb.Append(".qbReqItem{display:flex;align-items:baseline;gap:10px;padding:6px 8px;border:1px solid #2a2a2a;border-radius:8px;background:#151515}");
            sb.Append(".qbReqGlyph{display:inline-block;width:18px;text-align:center;font-weight:700}");
            sb.Append(".qbObjMap{display:inline-block;padding:2px 6px;border:1px solid #2f2f2f;border-radius:999px;background:#0f0f0f;font-size:11px;opacity:0.95}");
            sb.Append(".mono{font-family:ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, \"Liberation Mono\", \"Courier New\", monospace;font-size:11px;opacity:0.75}");
            sb.Append("@media (max-width: 760px){.qbOverlayCols{grid-template-columns:1fr}}");
            sb.Append("</style>");

            sb.Append("<div id=\"qbTraderOverlay\" class=\"qbOverlay\">");
            sb.Append("<div class=\"qbOverlayCard\">");
            sb.Append("<div class=\"qbOverlayHdr\">");
            sb.Append("<div><div class=\"qbOverlayTitleRow\"><div id=\"qbTraderOverlayTitle\" class=\"qbOverlayTitle\"></div><span id=\"qbTraderOverlayEventBadge\" class=\"qbEventTag\" style=\"display:none\">Event</span></div><div id=\"qbTraderOverlayDelay\" class=\"qbOverlaySub\"></div></div>");
            sb.Append("<button type=\"button\" id=\"qbTraderOverlayClose\" class=\"qbOverlayClose\">Close</button>");
            sb.Append("</div>");
            sb.Append("<div id=\"qbTraderOverlayCols\" class=\"qbOverlayCols\">");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Prerequisites</div><ul id=\"qbTraderPrereqList\" class=\"qbReqList\"></ul></div>");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Unlocks</div><ul id=\"qbTraderDependentList\" class=\"qbReqList\"></ul></div>");
            QuestDetailsOverlayShared.AppendRewardsColumn(sb, "qbTraderRewardsList");
            QuestDetailsOverlayShared.AppendFailConditionsColumn(sb, "qbTraderFailCol", "qbTraderFailList");
            sb.Append("<div><div class=\"qbOverlayColTitle\">Objectives</div><ul id=\"qbTraderObjectiveList\" class=\"qbReqList\"></ul></div>");
            sb.Append("</div>");
            sb.Append("</div>");
            sb.Append("</div>");

            sb.Append("<script>(function(){");
            QuestDetailsOverlayShared.AppendSharedClientRenderers(sb, includeStatusGlyph: false);
            sb.Append("var metaById={");

            foreach (var kvp in questById.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                var q = kvp.Value;
                var qid = kvp.Key;

                var prereqs = (q.PrerequisiteQuestIds ?? Array.Empty<string>())
                    .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                    .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var depsRaw = dependentsByQuestId.TryGetValue(qid, out var dlist) ? dlist : new List<string>();
                var deps = depsRaw
                    .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                    .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var startDelay = QuestBoardRenderHelpers.FormatStartDelay(q.AcceptDelaySecondsMin, q.AcceptDelaySecondsMax);

                sb.Append("'").Append(JsString(qid)).Append("':{");
                sb.Append("t:'").Append(JsString(q.Title ?? "(Unknown quest)")).Append("',");
                sb.Append("a:'").Append(JsString(startDelay ?? string.Empty)).Append("',");
                sb.Append("e:").Append(QuestBoardRenderHelpers.IsEventQuest(qid) ? "1" : "0").Append(',');
                sb.Append("r:[");
                var rewards = q.Rewards is null ? new List<QuestRewardDto>() : q.Rewards.ToList();
                for (var ri = 0; ri < rewards.Count; ri++)
                {
                    if (ri > 0) sb.Append(',');
                    var r = rewards[ri];
                    sb.Append("{t:'").Append(JsString(r.Type ?? string.Empty)).Append("',l:'").Append(JsString(r.Label ?? string.Empty)).Append("',a:").Append(r.Amount.HasValue ? r.Amount.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null").Append("}");
                }
                sb.Append("],");
                sb.Append("o:[");
                var objs = FlattenObjectives(q.Objectives).ToList();
                for (var i = 0; i < objs.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var o = objs[i];
                    var mapName = ResolveObjectiveMapName(o.Map);

                    var num = rows.FirstOrDefault(r => string.Equals(r.Quest.QuestId, qid, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(r.Objective.ConditionId, o.ConditionId, StringComparison.OrdinalIgnoreCase))?.ObjectiveNumber ?? string.Empty;
                    sb.Append("{n:'").Append(JsString(num)).Append("',m:'").Append(JsString(mapName)).Append("',k:'").Append(JsString(o.QuestType ?? string.Empty)).Append("',d:'").Append(JsString(o.ConditionText ?? string.Empty)).Append("',s:'").Append(JsString(o.CompletionState ?? string.Empty)).Append("'}");
                }
                sb.Append("],f:[");
                var fails = FlattenObjectives(q.FailConditions).ToList();
                for (var i = 0; i < fails.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var o = fails[i];
                    var mapName = ResolveObjectiveMapName(o.Map);
                    sb.Append("{n:'',m:'").Append(JsString(mapName)).Append("',k:'").Append(JsString(o.QuestType ?? string.Empty)).Append("',d:'").Append(JsString(o.ConditionText ?? string.Empty)).Append("',s:'").Append(JsString(o.CompletionState ?? string.Empty)).Append("'}");
                }
                sb.Append("],p:[");
                for (var i = 0; i < prereqs.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append("'").Append(JsString(prereqs[i])).Append("'");
                }
                sb.Append("],d:[");
                for (var i = 0; i < deps.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append("'").Append(JsString(deps[i])).Append("'");
                }
                sb.Append("]},");
            }

            sb.Append("};");
            sb.Append("var overlay=document.getElementById('qbTraderOverlay');");
            sb.Append("var colsEl=document.getElementById('qbTraderOverlayCols');");
            sb.Append("var titleEl=document.getElementById('qbTraderOverlayTitle');");
            sb.Append("var eventBadgeEl=document.getElementById('qbTraderOverlayEventBadge');");
            sb.Append("var delayEl=document.getElementById('qbTraderOverlayDelay');");
            sb.Append("var preEl=document.getElementById('qbTraderPrereqList');");
            sb.Append("var depEl=document.getElementById('qbTraderDependentList');");
            sb.Append("var rewEl=document.getElementById('qbTraderRewardsList');");
            sb.Append("var failCol=document.getElementById('qbTraderFailCol');");
            sb.Append("var failEl=document.getElementById('qbTraderFailList');");
            sb.Append("var objEl=document.getElementById('qbTraderObjectiveList');");
            sb.Append("var closeBtn=document.getElementById('qbTraderOverlayClose');");
            sb.Append("function openQuest(qid){var m=metaById[qid]; if(!m){return;} titleEl.textContent=m.t; if(eventBadgeEl){eventBadgeEl.style.display=m.e?'inline-block':'none';} delayEl.textContent=(m.a?('Start Delay: '+m.a):''); qbRenderList(preEl, m.p||[], metaById); qbRenderList(depEl, m.d||[], metaById); qbRenderRewards(rewEl, m.r||[]); var hasFail=!!(m.f&&m.f.length); if(failCol&&failEl&&colsEl){failCol.style.display=hasFail?'block':'none'; if(hasFail){colsEl.classList.add('hasFail'); qbRenderFailObjectives(failEl, m.f||[]);} else {colsEl.classList.remove('hasFail'); failEl.innerHTML='';}} qbRenderObjectives(objEl, m.o||[]); overlay.style.display='flex';}");
            sb.Append("function close(){overlay.style.display='none'; if(eventBadgeEl){eventBadgeEl.style.display='none';} if(colsEl){colsEl.classList.remove('hasFail');} if(failCol){failCol.style.display='none';} preEl.innerHTML=''; depEl.innerHTML=''; if(rewEl){rewEl.innerHTML='';} if(failEl){failEl.innerHTML='';} objEl.innerHTML='';}");
            sb.Append("if(closeBtn){closeBtn.addEventListener('click',close);} overlay.addEventListener('click',function(e){if(e.target===overlay)close();}); document.addEventListener('keydown',function(e){if(e.key==='Escape')close();});");
            sb.Append("var links=document.querySelectorAll('.qbQuestLink'); for(var i=0;i<links.length;i++){links[i].addEventListener('click',function(){var id=this.getAttribute('data-quest-id'); if(id) openQuest(id);});}");
            sb.Append("})();</script>");
        }

    private static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;

            if (n.Children is null || n.Children.Count == 0)
            {
                continue;
            }

            for (var i = n.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(n.Children[i]);
            }
        }
    }

    private static string ResolveObjectiveMapName(MapRefDto? map)
    {
        if (map is null)
        {
            return "No Location";
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var names = map.Names is not null && map.Names.Count == map.Ids.Count
                ? map.Names
                : map.Ids;
            return string.Join("\n", names.Where(n => !string.IsNullOrWhiteSpace(n)));
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            return map.Name!;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return map.Id!;
        }

        return "No Location";
    }

}
