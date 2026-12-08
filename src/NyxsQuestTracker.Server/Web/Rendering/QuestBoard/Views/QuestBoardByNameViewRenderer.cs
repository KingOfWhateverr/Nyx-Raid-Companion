using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByNameViewRenderer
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
        Func<string, string> mapDisplayName)
    {
        var questGroups = rows
            .GroupBy(
                r => r.Quest.QuestId ?? "",
                StringComparer.OrdinalIgnoreCase)
            // Preserve upstream quest ordering: the earliest row (pre-order) defines group order.
            .OrderBy(g => g.Min(r => r.Order))
            .ThenBy(
                g => g.Key,
                StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var qg in questGroups)
        {
            var questTitle = qg.FirstOrDefault()?.Quest.Title ?? "(Unknown quest)";
            var isModded = qg.Any(r => r.Quest.IsModded);
            QuestBoardRenderHelpers.AppendSectionHeader(sb, html, questTitle, QuestBoardRenderHelpers.LeafCount(qg), isModded);
            QuestBoardRenderHelpers.AppendTableStart(sb, "Map", "Trader", "Description", "Type");

            // Preserve upstream objective ordering.
            foreach (var r in qg.OrderBy(r => r.Order))
            {
                sb.Append("<tr>");
                sb.Append("<td>");
                QuestBoardRenderHelpers.AppendObjectiveMapBadge(sb, html, r.Objective.Map, mapDisplayName);
                sb.Append("</td>");
                sb.Append("<td>").Append(html(r.Trader.Name ?? "(Unknown trader)")).Append("</td>");
                QuestBoardRenderHelpers.AppendObjectiveStateAndTextCell(sb, html, r);
                sb.Append("<td>").Append(html(r.Objective.QuestType ?? "")).Append("</td>");
                sb.Append("</tr>");
            }

            QuestBoardRenderHelpers.AppendTableEndAndSectionEnd(sb);
        }
    }
}
