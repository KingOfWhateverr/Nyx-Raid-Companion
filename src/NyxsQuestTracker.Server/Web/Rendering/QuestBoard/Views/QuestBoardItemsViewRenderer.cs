using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Server.Web;

using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardItemsViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.Html);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(sb, rows, static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v));

    private static void RenderCore(StringBuilder sb, IReadOnlyList<Row> rows, Func<string?, string> html)
    {
        // Flatten objective-linked item requirements, then group them into totals.
        var entries = rows
            .SelectMany(r =>
            {
                var reqs = r.Objective.RequiredItems;
                if (reqs is null || reqs.Count == 0)
                    return Enumerable.Empty<ItemReqEntry>();

                return reqs
                    .Where(req => req is not null && req.TargetItemTpls.Count > 0 && req.Quantity > 0)
                    .Where(req => req.IsQuestItem != true)
                    .Where(_ => !IsFindItemConditionType(r.Objective.QuestType))
                    .Select(req => new ItemReqEntry(
                        TraderName: r.Trader.Name ?? "(Unknown trader)",
                        QuestTitle: r.Quest.Title ?? "(Unknown quest)",
                        ObjectiveId: r.Objective.ObjectiveId ?? "",
                        ObjectiveType: r.Objective.QuestType ?? "",
                        ConditionText: r.Objective.ConditionText ?? "",
                        FoundInRaid: req.FoundInRaid,
                        Quantity: req.Quantity,
                        TargetMatch: req.TargetMatch ?? "",
                        TargetItemTpls: req.TargetItemTpls,
                        TargetItemLabels: req.TargetItemLabels
                    ));
            })
            .ToList();

        static string DedupEntryKey(ItemReqEntry e)
        {
            var tpls = e.TargetItemTpls
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

            return $"{e.TraderName}|{e.QuestTitle}|{e.ObjectiveType}|{e.ConditionText}|{e.Quantity}|{(e.FoundInRaid ? '1' : '0')}|{e.TargetMatch}|{string.Join(',', tpls)}";
        }

        // Defensive de-duplication: some quest/objective shapes can surface the same requirement twice
        // (e.g., wrapper/leaf pairing). Collapse identical entries before totals/grouping.
        entries = entries
            .DistinctBy(DedupEntryKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (entries.Count == 0)
        {
            sb.Append("<p class=\"dim\">No required-item objectives matched the current filters.</p>");
            return;
        }

        static string KeyFor(ItemReqEntry e)
        {
            // Preserve “choose one” requirements as a single key.
            var tpls = e.TargetItemTpls
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase);

            return $"{(e.FoundInRaid ? '1' : '0')}|{e.TargetMatch}|{string.Join(',', tpls)}";
        }

        var groups = entries
            .GroupBy(KeyFor, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ItemReqGroup(
                Key: g.Key,
                FoundInRaid: g.First().FoundInRaid,
                TargetMatch: g.First().TargetMatch,
                TargetItemTpls: g.First().TargetItemTpls,
                TargetItemLabels: g.First().TargetItemLabels,
                TotalQuantity: SumQuantitiesWithoutDoubleCountingFindVsHandover(g),
                Entries: g.ToList()
            ))
            .OrderByDescending(g => g.TotalQuantity)
            .ThenBy(g => g.FoundInRaid)
            .ThenBy(g => GroupTitleFor(g), StringComparer.OrdinalIgnoreCase)
            .ToList();

        sb.Append("<h2>Items</h2>");
        sb.Append("<div class=\"qbItemsLayout\">");

        sb.Append("<div class=\"qbItemsList\">");
        sb.Append("<div class=\"qbItemsListHeader\">Required Items</div>");
        sb.Append("<div id=\"qbItemsGroups\" class=\"qbItemsGroups\">");

        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var options = ItemOptionsFor(g);
            var title = GroupTitleFor(g);
            var isAnyOf = options.Count > 1;
            var objectiveIds = g.Entries
                .Select(e => e.ObjectiveId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var objectiveIdCsv = string.Join(',', objectiveIds);

            sb.Append("<div class=\"qbItemsGroupRow")
                .Append(i == 0 ? " active" : string.Empty)
                .Append("\" data-qb-item-group=\"")
                .Append(i)
                .Append("\">");
            sb.Append("<div class=\"qbItemsGroupTop\">");
            sb.Append("<div class=\"qbItemsGroupName\">")
                .Append(html(title))
                .Append("</div>");
            sb.Append("<div class=\"qbItemsGroupMeta\"><span class=\"qbItemsGroupCount\" data-qb-item-group-count=\"1\">0/")
                .Append(objectiveIds.Count)
                .Append("</span></div>");
            sb.Append("</div>");

            sb.Append("<div class=\"qbItemProgressRow\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
                .Append(objectiveIds.Count)
                .Append("\" data-objective-ids=\"")
                .Append(html(objectiveIdCsv))
                .Append("\">");
            sb.Append("<div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div>");
            sb.Append("<div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div>");
            sb.Append("</div>");
            sb.Append("</div>");
        }

        sb.Append("</div>");
        sb.Append("</div>");

        sb.Append("<div class=\"qbItemsInfo\">");
        sb.Append("<div id=\"qbItemsInfo\" class=\"qbItemsInfoInner\">");

        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var groupHasHandIn = g.Entries.Any(e => IsHandInConditionType(e.ObjectiveType));
            var options = ItemOptionsFor(g);
            var isAnyOf = options.Count > 1;
            var title = isAnyOf ? $"Any of ({options.Count})" : options[0];
            var objectiveIds = g.Entries
                .Select(e => e.ObjectiveId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var objectiveIdCsv = string.Join(',', objectiveIds);

            sb.Append("<section class=\"qbItemsDetail")
                .Append(i == 0 ? " active" : string.Empty)
                .Append("\" data-qb-item-detail=\"")
                .Append(i)
                .Append("\">");

            sb.Append("<div class=\"qbItemsDetailTitle\"><div class=\"name\">")
                .Append(html(title))
                .Append("</div><span class=\"qbItemsDetailCount\" data-qb-item-group-count=\"1\">0/")
                .Append(objectiveIds.Count)
                .Append("</span></div>");

            sb.Append("<div class=\"qbItemsDetailTopProgress\">");
            sb.Append("<div class=\"qbItemProgressRow qbItemsDetailProgress\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
                .Append(objectiveIds.Count)
                .Append("\" data-objective-ids=\"")
                .Append(html(objectiveIdCsv))
                .Append("\">");
            sb.Append("<div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div>");
            sb.Append("<div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div>");
            sb.Append("</div>");
            sb.Append("</div>");

            if (isAnyOf)
            {
                sb.Append("<div class=\"anyof-list\">");
                foreach (var opt in options)
                {
                    sb.Append("<div class=\"anyof-item\">").Append(html(opt)).Append("</div>");
                }

                sb.Append("</div>");
            }

            sb.Append("<table class=\"qbItemSubTable\"><colgroup><col class=\"qbItemCol-qty\"/><col class=\"qbItemCol-quest\"/><col class=\"qbItemCol-trader\"/><col class=\"qbItemCol-fir\"/><col class=\"qbItemCol-progress\"/></colgroup><thead><tr><th>Quantity</th><th>Quest</th><th>Trader</th><th class=\"qbItemFirHead\">FiR?</th><th>Progress</th></tr></thead><tbody>");

            foreach (var e in g.Entries
                         .OrderBy(x => x.QuestTitle, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(x => x.TraderName, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(x => x.ObjectiveId, StringComparer.OrdinalIgnoreCase))
            {
                var isCounted = !groupHasHandIn || IsHandInConditionType(e.ObjectiveType);
                sb.Append("<tr>");
                sb.Append("<td><span class=\"mono\">").Append(isCounted ? e.Quantity.ToString() : "-").Append("</span></td>");
                sb.Append("<td>").Append(html(e.QuestTitle)).Append("</td>");
                sb.Append("<td>").Append(html(e.TraderName)).Append("</td>");
                sb.Append("<td class=\"qbItemFirCell\">")
                    .Append(e.FoundInRaid ? "✓" : string.Empty)
                    .Append("</td>");
                sb.Append("<td><div class=\"qbItemProgressRow qbItemObjectiveProgress\" data-qb-item-objective-progress=\"1\" data-objective-id=\"")
                    .Append(html(e.ObjectiveId))
                    .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarObjective\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><span class=\"qbItemProgressPercent\" data-qb-item-objective-percent=\"1\">0%</span><span class=\"qbItemProgressCount\" data-qb-item-objective-count=\"1\">0/0</span></div></td>");
                sb.Append("</tr>");
            }

            sb.Append("</tbody></table>");
            sb.Append("</section>");
        }

        sb.Append("</div>");
        sb.Append("</div>");
        sb.Append("</div>");

        static IReadOnlyList<string> ItemOptionsFor(ItemReqGroup g)
        {
            if (g.TargetItemTpls.Count == 0)
            {
                return new[] { "(Unknown item)" };
            }

            var labels = g.TargetItemLabels;
            if (labels is not null && labels.Count == g.TargetItemTpls.Count)
            {
                return labels;
            }

            return g.TargetItemTpls;
        }

        static string GroupTitleFor(ItemReqGroup g)
        {
            var opts = ItemOptionsFor(g);
            if (opts.Count <= 1)
                return opts[0];

            var conditionText = g.Entries
                .Select(e => e.ConditionText)
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

            if (string.IsNullOrWhiteSpace(conditionText))
                return $"Any of ({opts.Count})";

            return SimplifyConditionTitle(conditionText);
        }

        static string SimplifyConditionTitle(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            var value = text.Trim();
            static bool TrimLeading(ref string source, string prefix)
            {
                if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return false;

                source = source[prefix.Length..].TrimStart();
                return true;
            }

            var changed = true;
            while (changed)
            {
                changed = false;
                changed |= TrimLeading(ref value, "Hand over ");
                changed |= TrimLeading(ref value, "Turn in ");
                changed |= TrimLeading(ref value, "Find ");
                changed |= TrimLeading(ref value, "Obtain ");
                changed |= TrimLeading(ref value, "Get ");
                changed |= TrimLeading(ref value, "the ");
                changed |= TrimLeading(ref value, "any ");
                changed |= TrimLeading(ref value, "found in raid ");
                changed |= TrimLeading(ref value, "item: ");
            }

            return string.IsNullOrWhiteSpace(value) ? text.Trim() : value;
        }

        static int SumQuantitiesWithoutDoubleCountingFindVsHandover(IGrouping<string, ItemReqEntry> g)
        {
            // Some quests model “bring X” as two conditions:
            // - FindItem (FIR gate / discovery)
            // - HandoverItem (consumes the item)
            // Counting both inflates totals (e.g. 10 Find + 10 Handover should still mean 10 items needed).
            //
            // Heuristic:
            // - If any hand-in condition exists within this group, count ONLY hand-in quantities.
            // - Otherwise count all quantities.
            var hasHandIn = g.Any(e => IsHandInConditionType(e.ObjectiveType));
            return hasHandIn
                ? g.Where(e => IsHandInConditionType(e.ObjectiveType)).Sum(e => e.Quantity)
                : g.Sum(e => e.Quantity);
        }

        static bool IsHandInConditionType(string? t)
        {
            if (string.IsNullOrWhiteSpace(t))
                return false;

            return t.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
                   || t.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
                   || t.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsFindItemConditionType(string? t)
        {
            if (string.IsNullOrWhiteSpace(t))
                return false;

            return t.Equals("FindItem", StringComparison.OrdinalIgnoreCase);
        }
    }
}
