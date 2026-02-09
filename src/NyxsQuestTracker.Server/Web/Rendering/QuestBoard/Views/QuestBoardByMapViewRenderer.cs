using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

using Row = Row;

internal sealed class QuestBoardByMapViewRenderer
{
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
        string KeyFor(Row r)
        {
            var id = r.Objective.Map?.Id;
            if (string.IsNullOrWhiteSpace(id))
            {
                return "__unresolved__";
            }

            // Collapse known aliases (e.g. sandbox_high) into a single logical key.
            return MapIdentityRegistry.TryResolveCanonicalId(id!) ?? id!;
        }

        var groups = rows
            .GroupBy(KeyFor, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => QuestBoardRenderHelpers.MapSortKey(g.Key), StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var g in groups)
        {
            var mapName = ResolveMapName(g.Key, g, mapDisplayName ?? QuestBoardRenderHelpers.MapDisplayName);
            QuestBoardRenderHelpers.AppendSectionHeader(sb, html, mapName, QuestBoardRenderHelpers.LeafCount(g));
            // Keep table headers 1:1 aligned with the actual column grid.
            // Column 1 is an intentional spacer used to indent objective rows under quest headers.
            QuestBoardRenderHelpers.AppendTableStart(sb, "", "Quest Name", "Trader", "Type", "Description", "Quest ID", "Objective/Condition IDs");

            var orderedRows = g.OrderBy(r => r.Order).ToList();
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
                .OrderBy(g => questOrder.TryGetValue(g.Key, out var i) ? i : int.MaxValue)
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

                sb.Append(html(questTitle));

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
                    sb.Append("<td>").Append(html(r.Objective.QuestType ?? "")).Append("</td>");
                    QuestBoardRenderHelpers.AppendObjectiveStateAndTextCell(sb, html, r);
                    sb.Append("<td class=\"dim qbQuestIdCell\"></td>");
                    sb.Append("<td class=\"mono qbObjectiveIdCell\">");
                    var objectiveId = r.Objective.ObjectiveId ?? string.Empty;
                    var conditionId = r.Objective.ConditionId ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(objectiveId))
                    {
                        sb.Append("<div>").Append(html(objectiveId)).Append("</div>");
                    }

                    if (!string.IsNullOrWhiteSpace(conditionId))
                    {
                        sb.Append("<div class=\"dim\">").Append(html(conditionId)).Append("</div>");
                    }
                    sb.Append("</td>");
                    sb.Append("</tr>");
                }
            }

            QuestBoardRenderHelpers.AppendTableEndAndSectionEnd(sb);
        }
    }

    private static string ResolveMapName(string key, IGrouping<string, Row> group, Func<string, string> mapDisplayName)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "Unresolved";
        }

        // Prefer curated pretty names (including synthetic buckets) when available.
        // This prevents the UI from collapsing canonical ids into raw DB tokens like "sandbox".
        var fromMapTable = mapDisplayName(key);
        if (!string.IsNullOrWhiteSpace(fromMapTable) &&
            !string.Equals(fromMapTable, "Unknown", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fromMapTable, key, StringComparison.OrdinalIgnoreCase))
        {
            return fromMapTable;
        }

        // Fallback: server-provided map name when curated mapping is unknown.
        var fromDto = group.Select(r => r.Objective.Map?.Name)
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
