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
            // Column 1 is an intentional spacer used to indent objective/condition rows.
            QuestBoardRenderHelpers.AppendTableStart(sb, "", "Trader", "Quest", "Type", "Description");

            // Preserve upstream quest + objective ordering.
            foreach (var r in g.OrderBy(r => r.Order))
            {
                sb.Append("<tr data-quest-id=\"")
                  .Append(html(r.Quest.QuestId))
                  .Append("\">");
                sb.Append("<td>").Append(html(r.Trader.Name ?? "(Unknown trader)")).Append("</td>");
                sb.Append("<td>").Append(html(r.Quest.Title ?? "(Unknown quest)")).Append("</td>");
                sb.Append("<td>").Append(html(r.Objective.QuestType ?? "")).Append("</td>");
                QuestBoardRenderHelpers.AppendObjectiveStateAndTextCell(sb, html, r);
                sb.Append("</tr>");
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