using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardProgressQuestsViewRenderer
{
    private sealed record UnlockRequirement(string TraderName, string QuestId);

    private static readonly UnlockRequirement[] UnlockRequirements =
    {
        new("Peacekeeper", "5a27d2af86f7744e1115b323"),
        new("Lightkeeper", "625d700cc48e6c62a440fab5"),
        new("Jaeger", "5d2495a886f77425cd51e403"),
        new("BTR Driver", "6752f6d83038f7df520c83e8"),
        new("Ref", "6834145ebc1f443d7603c8a7")
    };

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

        var prereqLookup = BuildPrerequisiteLookup(traders);
        var unlockQuestByTrader = UnlockRequirements.ToDictionary(
            req => req.TraderName,
            req => req.QuestId,
            StringComparer.OrdinalIgnoreCase);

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
            var unlockQuestIds = ResolveUnlockQuestIds(name, prereqLookup, unlockQuestByTrader);
            var unlockQuestCsv = unlockQuestIds.Count > 0 ? string.Join(',', unlockQuestIds) : string.Empty;
            var unlockQuestCount = unlockQuestIds.Count;

            var traderHref = "/questboard/?view=trader&trader=" + Uri.EscapeDataString(traderId)
                + "&hideCompleted=" + (ctx.HideCompleted ? "1" : "0")
                + "&hideLocked=" + (ctx.HideLocked ? "1" : "0");
            sb.Append("<a class=\"qbProgressCard\" href=\"")
                .Append(ctx.Html(traderHref))
                .Append("\" aria-label=\"")
                .Append(ctx.Html($"Open {name} quests"))
                .Append("\" data-qb-progress-quest=\"1\" data-trader-id=\"")
                .Append(ctx.Html(traderId))
                .Append("\" data-quest-count=\"")
                .Append(questCount)
                .Append("\" data-quest-ids=\"")
                .Append(ctx.Html(questIdCsv))
                .Append("\"");

            if (unlockQuestCount > 0)
            {
                sb.Append(" data-qb-unlock-quest=\"1\" data-unlock-count=\"")
                    .Append(unlockQuestCount)
                    .Append("\" data-unlock-quest-ids=\"")
                    .Append(ctx.Html(unlockQuestCsv))
                    .Append("\"");
            }

            sb.Append(">");

            sb.Append("<div class=\"qbProgressHeader\">");
            sb.Append("<div class=\"qbProgressTitle\">");
            sb.Append("<div class=\"qbProgressName\">")
                .Append(ctx.Html(name))
                .Append("</div>");
            sb.Append("<div class=\"qbProgressMeta\"><span class=\"qbProgressLoyalty\" data-qb-trader-loyalty=\"1\" data-trader-id=\"")
                .Append(ctx.Html(traderId))
                .Append("\">LL—</span></div>");
            sb.Append("</div>");

            if (unlockQuestCount > 0)
            {
                sb.Append("<div class=\"qbProgressUnlockRow\">");
                sb.Append("<div class=\"qbProgressBarLabel\">Unlock:</div>");
                sb.Append("<div class=\"qbProgressBar qbProgressUnlockBar\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\">");
                sb.Append("<div class=\"qbProgressBarFill qbProgressUnlockFill\" style=\"width:0%\"></div>");
                sb.Append("</div>");
                sb.Append("<div class=\"qbProgressPercent\" data-qb-unlock-percent=\"1\">0%</div>");
                sb.Append("<div class=\"qbProgressCount\" data-qb-unlock-count=\"1\">0/")
                    .Append(unlockQuestCount)
                    .Append("</div>");
                sb.Append("</div>");
            }

            sb.Append("</div>");

            sb.Append("<div class=\"qbProgressBody\">");
            sb.Append("<div class=\"qbProgressMedia\">");
            sb.Append("<img class=\"qbProgressAvatar\" alt=\"")
                .Append(ctx.Html(name))
                .Append("\" src=\"")
                .Append(ctx.Html(avatar))
                .Append("\"/>");
            sb.Append("</div>");

            sb.Append("<div class=\"qbProgressContent\">");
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
            sb.Append("</div>");
            sb.Append("</a>");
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

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildPrerequisiteLookup(IReadOnlyList<QuestTreeTraderDto> traders)
    {
        var prereqs = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in traders)
        {
            foreach (var quest in trader.Quests)
            {
                if (string.IsNullOrWhiteSpace(quest.QuestId))
                {
                    continue;
                }

                var questId = quest.QuestId.Trim();
                prereqs[questId] = quest.PrerequisiteQuestIds ?? Array.Empty<string>();
            }
        }

        return prereqs;
    }

    private static IReadOnlyList<string> ResolveUnlockQuestIds(
        string traderName,
        IReadOnlyDictionary<string, IReadOnlyList<string>> prereqLookup,
        IReadOnlyDictionary<string, string> unlockQuestByTrader)
    {
        if (!unlockQuestByTrader.TryGetValue(traderName, out var unlockQuestId))
        {
            return Array.Empty<string>();
        }

        if (string.IsNullOrWhiteSpace(unlockQuestId))
        {
            return Array.Empty<string>();
        }

        var ordered = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(string questId)
        {
            if (string.IsNullOrWhiteSpace(questId))
            {
                return;
            }

            var normalized = questId.Trim();
            if (!seen.Add(normalized))
            {
                return;
            }

            if (prereqLookup.TryGetValue(normalized, out var prereqs))
            {
                foreach (var prereq in prereqs)
                {
                    Visit(prereq);
                }
            }

            ordered.Add(normalized);
        }

        Visit(unlockQuestId);
        return ordered;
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
