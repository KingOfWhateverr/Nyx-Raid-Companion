using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardProgressQuestsViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        if (ctx.Snapshot is null)
        {
            sb.Append("<p class=\"dim\">No snapshot available.</p>");
            return;
        }

        var traders = ctx.Snapshot.Traders ?? Array.Empty<QuestTreeTraderDto>();
        if (traders.Count == 0)
        {
            sb.Append("<p class=\"dim\">No traders available.</p>");
            return;
        }

        var ordered = traders
            .OrderBy(t => QuestBoardRenderHelpers.TraderUiOrderIndex(t.TraderId))
            .ThenBy(t => t.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        sb.Append("<section class=\"qbProgressSection\">");
        sb.Append("<div class=\"qbProgressGrid\">");

        foreach (var trader in ordered)
        {
            var questIds = trader.Quests
                .Select(q => q.QuestId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var questCount = questIds.Count;
            var traderId = trader.TraderId ?? string.Empty;
            var name = ResolveTraderName(ctx, trader) ?? "(Unknown trader)";
            var avatar = ResolveTraderAvatar(ctx, name, traderId);
            var questIdCsv = string.Join(',', questIds);

            sb.Append("<article class=\"qbProgressCard\" data-qb-progress-quest=\"1\" data-trader-id=\"")
                .Append(ctx.Html(traderId))
                .Append("\" data-quest-count=\"")
                .Append(questCount)
                .Append("\" data-quest-ids=\"")
                .Append(ctx.Html(questIdCsv))
                .Append("\">");

            sb.Append("<div class=\"qbProgressMedia\">");
            sb.Append("<img class=\"qbProgressAvatar\" alt=\"")
                .Append(ctx.Html(name))
                .Append("\" src=\"")
                .Append(ctx.Html(avatar))
                .Append("\"/>");
            sb.Append("</div>");

            sb.Append("<div class=\"qbProgressContent\">");
            sb.Append("<div class=\"qbProgressHeader\">");
            sb.Append("<div class=\"qbProgressName\">")
                .Append(ctx.Html(name))
                .Append("</div>");
            sb.Append("<div class=\"qbProgressMeta\">Loyalty Level: <span class=\"qbProgressLoyalty\" data-qb-trader-loyalty=\"1\" data-trader-id=\"")
                .Append(ctx.Html(traderId))
                .Append("\">—</span></div>");
            sb.Append("</div>");

            sb.Append("<div class=\"qbProgressBarRow\">");
            sb.Append("<div class=\"qbProgressBarLabel\">Quests:</div>");
            sb.Append("<div class=\"qbProgressBar\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\">");
            sb.Append("<div class=\"qbProgressBarFill\" style=\"width:0%\"></div>");
            sb.Append("</div>");
            sb.Append("<div class=\"qbProgressPercent\" data-qb-progress-percent=\"1\">0%</div>");
            sb.Append("<div class=\"qbProgressCount\" data-qb-progress-count=\"1\">0/")
                .Append(questCount)
                .Append("</div>");
            sb.Append("</div>");

            sb.Append("</div>");
            sb.Append("</article>");
        }

        sb.Append("</div>");
        sb.Append("</section>");
    }

    private static string? ResolveTraderName(RenderContext ctx, QuestTreeTraderDto trader)
    {
        if (ctx.TraderNameById.TryGetValue(trader.TraderId, out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return trader.Name;
    }

    private static string ResolveTraderAvatar(RenderContext ctx, string label, string traderId)
    {
        if (ctx.TraderAvatarById.TryGetValue(traderId, out var imageUrl) && !string.IsNullOrWhiteSpace(imageUrl))
        {
            return imageUrl;
        }

        return SvgAvatarDataUri(label, TraderColor(label));
    }

    private static string TraderColor(string traderName)
    {
        if (string.Equals(traderName, "Prapor", StringComparison.OrdinalIgnoreCase)) return "#f97316";
        if (string.Equals(traderName, "Therapist", StringComparison.OrdinalIgnoreCase)) return "#22c55e";
        if (string.Equals(traderName, "Skier", StringComparison.OrdinalIgnoreCase)) return "#06b6d4";
        if (string.Equals(traderName, "Peacekeeper", StringComparison.OrdinalIgnoreCase)) return "#3b82f6";
        if (string.Equals(traderName, "Mechanic", StringComparison.OrdinalIgnoreCase)) return "#a855f7";
        if (string.Equals(traderName, "Ragman", StringComparison.OrdinalIgnoreCase)) return "#ec4899";
        if (string.Equals(traderName, "Jaeger", StringComparison.OrdinalIgnoreCase)) return "#eab308";
        if (string.Equals(traderName, "Fence", StringComparison.OrdinalIgnoreCase)) return "#9ca3af";
        if (string.Equals(traderName, "Lightkeeper", StringComparison.OrdinalIgnoreCase)) return "#14b8a6";
        if (string.Equals(traderName, "BTR Driver", StringComparison.OrdinalIgnoreCase)) return "#ef4444";
        if (string.Equals(traderName, "Ref", StringComparison.OrdinalIgnoreCase)) return "#84cc16";
        return "#64748b";
    }

    private static string SvgAvatarDataUri(string label, string color)
    {
        var text = Initials(label);
        var svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='120' height='120' viewBox='0 0 64 64'>" +
                  $"<rect x='2' y='2' width='60' height='60' rx='14' ry='14' fill='#0f1115' stroke='{color}' stroke-width='3'/>" +
                  $"<text x='32' y='38' text-anchor='middle' font-family='system-ui,Segoe UI,Roboto,Helvetica,Arial,sans-serif' font-size='18' fill='#e6e6e6'>{HtmlEscaper.Encode(text)}</text>" +
                  "</svg>";

        return "data:image/svg+xml;utf8," + Uri.EscapeDataString(svg);
    }

    private static string Initials(string label)
    {
        if (string.IsNullOrWhiteSpace(label)) return "?";

        var parts = label.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        if (parts.Length == 1)
        {
            var s = parts[0];
            return s.Length <= 2 ? s.ToUpperInvariant() : s.Substring(0, 2).ToUpperInvariant();
        }

        return (parts[0].Substring(0, 1) + parts[^1].Substring(0, 1)).ToUpperInvariant();
    }
}
