using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

using Row = Row;

internal sealed class QuestBoardByMapViewRenderer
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
        Func<string, string>? mapDisplayName = null)
    {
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

        // Track concrete map buckets per quest so unresolved objectives from mixed-map quests
        // can be shown under their quest's resolved maps instead of creating noisy Unresolved duplicates.
        var resolvedBucketsByQuestId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var questId = r.Quest.QuestId;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            if (!resolvedBucketsByQuestId.TryGetValue(questId, out var resolved))
            {
                resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                resolvedBucketsByQuestId[questId] = resolved;
            }

            var ids = r.Objective.Map?.Ids;
            if (ids is not null && ids.Count > 0)
            {
                foreach (var raw in ids)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    var canonical = QuestBoardRenderHelpers.NormalizeMapBucketId(raw) ?? raw;
                    resolved.Add(canonical);
                }

                continue;
            }

            var single = r.Objective.Map?.Id;
            if (!string.IsNullOrWhiteSpace(single))
            {
                var canonical = QuestBoardRenderHelpers.NormalizeMapBucketId(single) ?? single;
                resolved.Add(canonical);
            }
        }

        // A single leaf can legitimately apply to multiple maps (e.g. multi-map Location constraints).
        // In the "By Map" view, those leaves should appear under every applicable map.
        var buckets = new Dictionary<string, List<Row>>(StringComparer.OrdinalIgnoreCase);

        void AddToBucket(string key, Row r)
        {
            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<Row>();
                buckets[key] = list;
            }

            list.Add(r);
        }

        foreach (var r in rows)
        {
            var ids = r.Objective.Map?.Ids;
            if (ids is not null && ids.Count > 0)
            {
                foreach (var raw in ids)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    var canonical = QuestBoardRenderHelpers.NormalizeMapBucketId(raw) ?? raw;
                    AddToBucket(canonical, r);
                }

                continue;
            }

            var single = r.Objective.Map?.Id;
            if (string.IsNullOrWhiteSpace(single))
            {
                var questId = r.Quest.QuestId;
                if (!string.IsNullOrWhiteSpace(questId) &&
                    resolvedBucketsByQuestId.TryGetValue(questId, out var resolvedBuckets) &&
                    resolvedBuckets.Count > 0)
                {
                    foreach (var resolvedBucket in resolvedBuckets)
                    {
                        AddToBucket(resolvedBucket, r);
                    }
                }
                else
                {
                    AddToBucket("__unresolved__", r);
                }

                continue;
            }

            var singleCanonical = QuestBoardRenderHelpers.NormalizeMapBucketId(single) ?? single;
            AddToBucket(singleCanonical, r);
        }

        var groups = buckets
            .OrderBy(kvp => QuestBoardRenderHelpers.MapSortKey(kvp.Key), StringComparer.OrdinalIgnoreCase)
            .Select(kvp => (Key: kvp.Key, Rows: (IReadOnlyList<Row>)kvp.Value))
            .ToList();

        foreach (var g in groups)
        {
            var mapName = ResolveMapName(g.Key, g.Rows, mapDisplayName ?? QuestBoardRenderHelpers.MapDisplayName);
            QuestBoardRenderHelpers.AppendSectionHeader(sb, html, mapName, QuestBoardRenderHelpers.LeafCount(g.Rows));
            // Keep table headers 1:1 aligned with the actual column grid.
            // Column 1 is an intentional spacer used to indent objective rows under quest headers.
            QuestBoardRenderHelpers.AppendTableStart(sb, "", "Quest Name", "Trader", "Description", "Type", "Quest ID", "Condition ID");

            var orderedRows = g.Rows.OrderBy(r => r.Order).ToList();
            var questOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var order = 0;
            foreach (var r in orderedRows)
            {
                var id = r.Quest.QuestId ?? "";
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
                .GroupBy(r => r.Quest.QuestId ?? "", StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => questOrder.TryGetValue(group.Key, out var i) ? i : int.MaxValue)
                .ToList();

            // Preserve upstream quest + objective ordering.
            foreach (var qg in questGroups)
            {
                var first = qg.FirstOrDefault();
                var questId = first?.Quest.QuestId ?? string.Empty;
                var questTitle = first?.Quest.Title ?? "(Unknown quest)";
                var minLevel = first?.Quest.MinLevel;
                var side = first?.Quest.RequiredSide;

                sb.Append("<tr class=\"qbQuestHdr\" data-quest-id=\"")
                  .Append(html(questId))
                  .Append("\">");

                sb.Append("<td class=\"dim\"></td><td>");
                sb.Append("<button type=\"button\" class=\"qbQuestLink\" data-quest-id=\"")
                    .Append(html(questId))
                    .Append("\">")
                    .Append(html(questTitle))
                    .Append("</button>");
                sb.Append(" <span class=\"badge qbQuestStatusBadge is-status-inactive\" data-quest-id=\"")
                    .Append(html(questId))
                    .Append("\">Locked</span>");

                if (QuestBoardRenderHelpers.IsEventQuest(questId))
                {
                    sb.Append(" <span class=\"qbEventTag\">Event</span>");
                }

                if (minLevel.HasValue)
                {
                    sb.Append(" <span class=\"badge\">Lv ").Append(minLevel.Value).Append("+</span>");
                }

                if (!string.IsNullOrWhiteSpace(side) && !string.Equals(side, "any", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(" <span class=\"badge\">").Append(html(side.ToUpperInvariant())).Append("</span>");
                }

                sb.Append("</td>");

                var traderName = first?.Trader.Name ?? "(Unknown trader)";
                sb.Append("<td>").Append(html(traderName)).Append("</td>");
                sb.Append("<td class=\"dim\"></td>");
                sb.Append("<td class=\"dim\"></td>");
                sb.Append("<td class=\"mono qbQuestIdCell\">").Append(html(questId)).Append("</td>");
                sb.Append("<td class=\"dim qbObjectiveIdCell\"></td></tr>");

                foreach (var r in qg.OrderBy(r => r.Order))
                {
                    sb.Append("<tr data-quest-id=\"")
                      .Append(html(questId))
                      .Append("\">");
                    sb.Append("<td class=\"dim\"></td>");
                    sb.Append("<td class=\"dim\"></td>");
                    sb.Append("<td class=\"dim\"></td>");
                    QuestBoardRenderHelpers.AppendObjectiveStateAndTextCell(sb, html, r);
                    sb.Append("<td class=\"qbQuestTypeCell\">").Append(html(r.Objective.QuestType ?? "")).Append("</td>");
                    sb.Append("<td class=\"dim qbQuestIdCell\"></td>");
                    sb.Append("<td class=\"mono qbObjectiveIdCell\">");
                    var conditionId = r.Objective.ConditionId ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(conditionId))
                    {
                        sb.Append(html(conditionId));
                    }
                    sb.Append("</td>");
                    sb.Append("</tr>");
                }
            }

            QuestBoardRenderHelpers.AppendTableEndAndSectionEnd(sb);
        }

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
        sb.Append(".qbOverlayColTitle{font-size:13px;font-weight:700;margin:0 0 8px 0;opacity:0.9}");
        sb.Append(".qbReqList{list-style:none;padding:0;margin:0;display:flex;flex-direction:column;gap:6px}");
        sb.Append(".qbReqItem{display:flex;align-items:baseline;gap:10px;padding:6px 8px;border:1px solid #2a2a2a;border-radius:8px;background:#151515}");
        sb.Append(".qbReqGlyph{display:inline-block;width:18px;text-align:center;font-weight:700}");
        sb.Append(".qbObjMap{display:inline-block;padding:2px 6px;border:1px solid #2f2f2f;border-radius:999px;background:#0f0f0f;font-size:11px;opacity:0.95}");
        sb.Append(".mono{font-family:ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, \"Liberation Mono\", \"Courier New\", monospace;font-size:11px;opacity:0.75}");
        sb.Append("@media (max-width: 760px){.qbOverlayCols{grid-template-columns:1fr}}");
        sb.Append("</style>");

        sb.Append("<div id=\"qbMapOverlay\" class=\"qbOverlay\">");
        sb.Append("<div class=\"qbOverlayCard\">");
        sb.Append("<div class=\"qbOverlayHdr\">");
        sb.Append("<div><div class=\"qbOverlayTitleRow\"><div id=\"qbMapOverlayTitle\" class=\"qbOverlayTitle\"></div><span id=\"qbMapOverlayEventBadge\" class=\"qbEventTag\" style=\"display:none\">Event</span></div><div id=\"qbMapOverlayDelay\" class=\"qbOverlaySub\"></div></div>");
        sb.Append("<button type=\"button\" id=\"qbMapOverlayClose\" class=\"qbOverlayClose\">Close</button>");
        sb.Append("</div>");
        sb.Append("<div id=\"qbMapOverlayCols\" class=\"qbOverlayCols\">");
        sb.Append("<div><div class=\"qbOverlayColTitle\">Prerequisites</div><ul id=\"qbMapPrereqList\" class=\"qbReqList\"></ul></div>");
        sb.Append("<div><div class=\"qbOverlayColTitle\">Unlocks</div><ul id=\"qbMapDependentList\" class=\"qbReqList\"></ul></div>");
        QuestDetailsOverlayShared.AppendRewardsColumn(sb, "qbMapRewardsList");
        QuestDetailsOverlayShared.AppendFailConditionsColumn(sb, "qbMapFailCol", "qbMapFailList");
        sb.Append("<div><div class=\"qbOverlayColTitle\">Objectives</div><ul id=\"qbMapObjectiveList\" class=\"qbReqList\"></ul></div>");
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
                var objMapName = ResolveObjectiveMapName(o.Map);

                var num = rows.FirstOrDefault(r => string.Equals(r.Quest.QuestId, qid, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(r.Objective.ConditionId, o.ConditionId, StringComparison.OrdinalIgnoreCase))?.ObjectiveNumber ?? string.Empty;
                sb.Append("{n:'").Append(JsString(num)).Append("',m:'").Append(JsString(objMapName)).Append("',k:'").Append(JsString(o.QuestType ?? string.Empty)).Append("',d:'").Append(JsString(o.ConditionText ?? string.Empty)).Append("',s:'").Append(JsString(o.CompletionState ?? string.Empty)).Append("'}");
            }
            sb.Append("],f:[");
            var fails = FlattenObjectives(q.FailConditions).ToList();
            for (var i = 0; i < fails.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var o = fails[i];
                var objMapName = ResolveObjectiveMapName(o.Map);

                sb.Append("{n:'',m:'").Append(JsString(objMapName)).Append("',k:'").Append(JsString(o.QuestType ?? string.Empty)).Append("',d:'").Append(JsString(o.ConditionText ?? string.Empty)).Append("',s:'").Append(JsString(o.CompletionState ?? string.Empty)).Append("'}");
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
        sb.Append("var overlay=document.getElementById('qbMapOverlay');");
        sb.Append("var colsEl=document.getElementById('qbMapOverlayCols');");
        sb.Append("var titleEl=document.getElementById('qbMapOverlayTitle');");
        sb.Append("var eventBadgeEl=document.getElementById('qbMapOverlayEventBadge');");
        sb.Append("var delayEl=document.getElementById('qbMapOverlayDelay');");
        sb.Append("var preEl=document.getElementById('qbMapPrereqList');");
        sb.Append("var depEl=document.getElementById('qbMapDependentList');");
        sb.Append("var rewEl=document.getElementById('qbMapRewardsList');");
        sb.Append("var failCol=document.getElementById('qbMapFailCol');");
        sb.Append("var failEl=document.getElementById('qbMapFailList');");
        sb.Append("var objEl=document.getElementById('qbMapObjectiveList');");
        sb.Append("var closeBtn=document.getElementById('qbMapOverlayClose');");
        sb.Append("function openQuest(qid){var m=metaById[qid]; if(!m){return;} titleEl.textContent=m.t; if(eventBadgeEl){eventBadgeEl.style.display=m.e?'inline-block':'none';} delayEl.textContent=(m.a?('Start Delay: '+m.a):''); qbRenderList(preEl, m.p||[], metaById); qbRenderList(depEl, m.d||[], metaById); if(rewEl){qbRenderRewards(rewEl, m.r||[]);} var hasFail=!!(m.f&&m.f.length); if(failCol&&failEl&&colsEl){failCol.style.display=hasFail?'block':'none'; if(hasFail){colsEl.classList.add('hasFail'); qbRenderFailObjectives(failEl, m.f||[]);} else {colsEl.classList.remove('hasFail'); failEl.innerHTML='';}} qbRenderObjectives(objEl, m.o||[]); overlay.style.display='flex';}");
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

    private static string ResolveMapName(string key, IReadOnlyList<Row> rows, Func<string, string> mapDisplayName)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "Unresolved";
        }

        // Prefer curated pretty names (including synthetic buckets) when available.
        // This prevents the UI from collapsing canonical ids into raw DB tokens like "sandbox".
        var fromMapTable = QuestBoardRenderHelpers.GetMapBucketLabel(key, mapDisplayName);
        if (!string.IsNullOrWhiteSpace(fromMapTable) &&
            !string.Equals(fromMapTable, "Unknown", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fromMapTable, key, StringComparison.OrdinalIgnoreCase))
        {
            return fromMapTable;
        }

        // Fallback: server-provided map name when curated mapping is unknown.
        var fromDto = rows.Select(r => r.Objective.Map?.Name)
            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        if (!string.IsNullOrWhiteSpace(fromDto))
        {
            // "sandbox" is a raw EFT token; display should be "Ground Zero" (handled by map display resolver).
            if (string.Equals(fromDto, "sandbox", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fromDto, "sandbox_high", StringComparison.OrdinalIgnoreCase))
            {
                return "Unknown";
            }

            return fromDto!;
        }

        return "Unknown";
    }
}
