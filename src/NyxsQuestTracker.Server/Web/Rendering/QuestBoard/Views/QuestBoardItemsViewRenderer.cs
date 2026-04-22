using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardItemsViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.Html);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(sb, rows, static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v));

    private static void RenderCore(StringBuilder sb, IReadOnlyList<Row> rows, Func<string?, string> html)
    {
        var entries = rows
            .SelectMany(r =>
            {
                var reqs = r.Objective.RequiredItems;
                if (reqs is null || reqs.Count == 0)
                    return Enumerable.Empty<ItemReqEntry>();

                return reqs
                    .Where(req => req is not null && req.TargetItemTpls.Count > 0 && req.Quantity > 0)
                    .Where(req => req.IsQuestItem != true)
                    .Select(req => new ItemReqEntry(
                        QuestId: r.Quest.QuestId ?? string.Empty,
                        TraderName: r.Trader.Name ?? "(Unknown trader)",
                        QuestTitle: r.Quest.Title ?? "(Unknown quest)",
                        ObjectiveId: r.Objective.ObjectiveId ?? string.Empty,
                        ObjectiveType: r.Objective.QuestType ?? string.Empty,
                        ConditionText: r.Objective.ConditionText ?? string.Empty,
                        FoundInRaid: req.FoundInRaid,
                        Quantity: req.Quantity,
                        TargetMatch: req.TargetMatch ?? string.Empty,
                        TargetItemTpls: req.TargetItemTpls,
                        TargetItemLabels: req.TargetItemLabels));
            })
            .DistinctBy(DedupEntryKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (entries.Count == 0)
        {
            sb.Append("<p class=\"dim\">No required-item objectives matched the current filters.</p>");
            return;
        }

        var standardEntries = entries
            .Where(e => !string.Equals(e.QuestId, CollectorItemsFilter.CollectorQuestId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var groups = standardEntries
            .GroupBy(KeyFor, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ItemReqGroup(
                Key: g.Key,
                FoundInRaid: g.First().FoundInRaid,
                TargetMatch: g.First().TargetMatch,
                TargetItemTpls: g.First().TargetItemTpls,
                TargetItemLabels: g.First().TargetItemLabels,
                TotalQuantity: SumQuantitiesWithoutDoubleCountingFindVsHandover(g),
                Entries: g.ToList()))
            .OrderByDescending(g => g.TotalQuantity)
            .ThenBy(g => g.FoundInRaid)
            .ThenBy(g => GroupTitleFor(g), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var collectorEntries = entries
            .Where(e => string.Equals(e.QuestId, CollectorItemsFilter.CollectorQuestId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => FirstLabel(e), StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.ObjectiveId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var collectorObjectiveIds = collectorEntries
            .Select(e => e.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        sb.Append("<h2>Items</h2>");
        if (collectorEntries.Count > 0)
        {
            sb.Append("<div class=\"qbItemsToolbar\"><button type=\"button\" id=\"qbCollectorToggle\" class=\"viewbtn\" aria-pressed=\"false\">Collector</button></div>");
        }

        sb.Append("<div class=\"qbItemsLayout\">");
        sb.Append("<div class=\"qbItemsList\">");
        sb.Append("<div class=\"qbItemsListHeader\">Required Items</div>");
        sb.Append("<div id=\"qbItemsGroups\" class=\"qbItemsGroups\">");

        var initialActiveKey = collectorEntries.Count > 0 ? "collector" : "0";
        if (collectorEntries.Count > 0)
        {
            AppendCollectorGroupRow(sb, html, collectorEntries, collectorObjectiveIds, active: true);
        }

        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            AppendStandardGroupRow(sb, html, group, i, initialActiveKey == i.ToString(CultureInfo.InvariantCulture), isCollectorQuestOnly: false);
        }

        sb.Append("</div></div>");
        sb.Append("<div class=\"qbItemsInfo\"><div id=\"qbItemsInfo\" class=\"qbItemsInfoInner\">");

        if (collectorEntries.Count > 0)
        {
            AppendCollectorDetail(sb, html, collectorEntries, collectorObjectiveIds, active: true);
        }

        for (var i = 0; i < groups.Count; i++)
        {
            AppendStandardDetail(sb, html, groups[i], i, initialActiveKey == i.ToString(CultureInfo.InvariantCulture));
        }

        sb.Append("</div></div></div>");
    }

    private static void AppendCollectorGroupRow(StringBuilder sb, Func<string?, string> html, IReadOnlyList<ItemReqEntry> collectorEntries, IReadOnlyList<string> objectiveIds, bool active)
    {
        var objectiveCsv = string.Join(',', objectiveIds);
        sb.Append("<div class=\"qbItemsGroupRow qbCollectorGroup")
            .Append(active ? " active" : string.Empty)
            .Append("\" data-qb-item-group=\"collector\" data-qb-collector-group=\"1\">");
        sb.Append("<div class=\"qbItemsGroupTop\"><div class=\"qbItemsGroupName\">Collector</div><div class=\"qbItemsGroupMeta\"><span class=\"qbItemsGroupCount\" data-qb-item-group-count=\"1\">0/")
            .Append(objectiveIds.Count)
            .Append("</span></div></div>");
        sb.Append("<div class=\"qbItemProgressRow\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
            .Append(objectiveIds.Count)
            .Append("\" data-objective-ids=\"")
            .Append(html(objectiveCsv))
            .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div></div>");
        sb.Append("</div>");
    }

    private static void AppendStandardGroupRow(StringBuilder sb, Func<string?, string> html, ItemReqGroup group, int index, bool active, bool isCollectorQuestOnly)
    {
        var objectiveIds = group.Entries
            .Select(e => e.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var objectiveCsv = string.Join(',', objectiveIds);
        sb.Append("<div class=\"qbItemsGroupRow")
            .Append(active ? " active" : string.Empty)
            .Append("\" data-qb-item-group=\"")
            .Append(index)
            .Append("\">");
        sb.Append("<div class=\"qbItemsGroupTop\"><div class=\"qbItemsGroupName\">")
            .Append(html(GroupTitleFor(group)))
            .Append("</div><div class=\"qbItemsGroupMeta\"><span class=\"qbItemsGroupCount\" data-qb-item-group-count=\"1\">0/")
            .Append(objectiveIds.Count)
            .Append("</span></div></div>");
        sb.Append("<div class=\"qbItemProgressRow\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
            .Append(objectiveIds.Count)
            .Append("\" data-objective-ids=\"")
            .Append(html(objectiveCsv))
            .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div></div>");
        sb.Append("</div>");
    }

    private static void AppendCollectorDetail(StringBuilder sb, Func<string?, string> html, IReadOnlyList<ItemReqEntry> collectorEntries, IReadOnlyList<string> objectiveIds, bool active)
    {
        var objectiveCsv = string.Join(',', objectiveIds);
        sb.Append("<section class=\"qbItemsDetail qbCollectorDetail")
            .Append(active ? " active" : string.Empty)
            .Append("\" data-qb-item-detail=\"collector\" data-qb-collector-group=\"1\">");
        sb.Append("<div class=\"qbItemsDetailTitle\"><div class=\"name\">Collector</div><span class=\"qbItemsDetailCount\" data-qb-item-group-count=\"1\">0/")
            .Append(objectiveIds.Count)
            .Append("</span></div>");
        sb.Append("<div class=\"qbItemsDetailTopProgress\"><div class=\"qbItemProgressRow qbItemsDetailProgress\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
            .Append(objectiveIds.Count)
            .Append("\" data-objective-ids=\"")
            .Append(html(objectiveCsv))
            .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div></div></div>");
        sb.Append("<table class=\"qbItemSubTable\"><colgroup><col class=\"qbItemCol-qty\"/><col/><col class=\"qbItemCol-fir\"/><col class=\"qbItemCol-progress\"/></colgroup><thead><tr><th>Quantity</th><th>Item</th><th class=\"qbItemFirHead\">FiR?</th><th>Progress</th></tr></thead><tbody>");
        foreach (var entry in collectorEntries)
        {
            sb.Append("<tr><td><span class=\"mono\">").Append(entry.Quantity).Append("</span></td><td>")
                .Append(html(FirstLabel(entry)))
                .Append("</td><td class=\"qbItemFirCell\">")
                .Append(entry.FoundInRaid ? "✓" : string.Empty)
                .Append("</td><td><div class=\"qbItemProgressRow qbItemObjectiveProgress\" data-qb-item-objective-progress=\"1\" data-objective-id=\"")
                .Append(html(entry.ObjectiveId))
                .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarObjective\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><span class=\"qbItemProgressPercent\" data-qb-item-objective-percent=\"1\">0%</span><span class=\"qbItemProgressCount\" data-qb-item-objective-count=\"1\">0/0</span></div></td></tr>");
        }
        sb.Append("</tbody></table></section>");
    }

    private static void AppendStandardDetail(StringBuilder sb, Func<string?, string> html, ItemReqGroup group, int index, bool active)
    {
        var objectiveIds = group.Entries
            .Select(e => e.ObjectiveId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var objectiveCsv = string.Join(',', objectiveIds);
        var options = ItemOptionsFor(group);
        var isAnyOf = options.Count > 1;
        var title = isAnyOf ? $"Any of ({options.Count})" : options[0];
        var groupHasHandIn = group.Entries.Any(e => IsHandInConditionType(e.ObjectiveType));

        sb.Append("<section class=\"qbItemsDetail")
            .Append(active ? " active" : string.Empty)
            .Append("\" data-qb-item-detail=\"")
            .Append(index)
            .Append("\">");
        sb.Append("<div class=\"qbItemsDetailTitle\"><div class=\"name\">")
            .Append(html(title))
            .Append("</div><span class=\"qbItemsDetailCount\" data-qb-item-group-count=\"1\">0/")
            .Append(objectiveIds.Count)
            .Append("</span></div>");
        sb.Append("<div class=\"qbItemsDetailTopProgress\"><div class=\"qbItemProgressRow qbItemsDetailProgress\" data-qb-item-group-progress=\"1\" data-objective-count=\"")
            .Append(objectiveIds.Count)
            .Append("\" data-objective-ids=\"")
            .Append(html(objectiveCsv))
            .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarGroup\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><div class=\"qbItemProgressMeta\"><span class=\"qbItemProgressPercent\" data-qb-item-group-percent=\"1\">0%</span></div></div></div>");
        if (isAnyOf)
        {
            sb.Append("<div class=\"anyof-list\">");
            foreach (var option in options)
            {
                sb.Append("<div class=\"anyof-item\">").Append(html(option)).Append("</div>");
            }
            sb.Append("</div>");
        }
        sb.Append("<table class=\"qbItemSubTable\"><colgroup><col class=\"qbItemCol-qty\"/><col class=\"qbItemCol-quest\"/><col class=\"qbItemCol-trader\"/><col class=\"qbItemCol-fir\"/><col class=\"qbItemCol-progress\"/></colgroup><thead><tr><th>Quantity</th><th>Quest</th><th>Trader</th><th class=\"qbItemFirHead\">FiR?</th><th>Progress</th></tr></thead><tbody>");
        var detailEntries = (groupHasHandIn ? group.Entries.Where(e => IsHandInConditionType(e.ObjectiveType)) : group.Entries)
            .OrderBy(x => x.QuestTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.TraderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ObjectiveId, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in detailEntries)
        {
            sb.Append("<tr><td><span class=\"mono\">").Append(entry.Quantity).Append("</span></td><td>")
                .Append(html(entry.QuestTitle))
                .Append("</td><td>")
                .Append(html(entry.TraderName))
                .Append("</td><td class=\"qbItemFirCell\">")
                .Append(entry.FoundInRaid ? "✓" : string.Empty)
                .Append("</td><td><div class=\"qbItemProgressRow qbItemObjectiveProgress\" data-qb-item-objective-progress=\"1\" data-objective-id=\"")
                .Append(html(entry.ObjectiveId))
                .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarObjective\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><span class=\"qbItemProgressPercent\" data-qb-item-objective-percent=\"1\">0%</span><span class=\"qbItemProgressCount\" data-qb-item-objective-count=\"1\">0/0</span></div></td></tr>");
        }
        sb.Append("</tbody></table></section>");
    }

    private static string FirstLabel(ItemReqEntry entry)
        => entry.TargetItemLabels?.FirstOrDefault(label => !string.IsNullOrWhiteSpace(label))
           ?? entry.TargetItemTpls.FirstOrDefault(tpl => !string.IsNullOrWhiteSpace(tpl))
           ?? "(Unknown item)";

    private static IReadOnlyList<string> ItemOptionsFor(ItemReqGroup group)
    {
        if (group.TargetItemTpls.Count == 0)
        {
            return new[] { "(Unknown item)" };
        }

        if (group.TargetItemLabels is not null && group.TargetItemLabels.Count == group.TargetItemTpls.Count)
        {
            return group.TargetItemLabels;
        }

        return group.TargetItemTpls;
    }

    private static string GroupTitleFor(ItemReqGroup group)
    {
        var options = ItemOptionsFor(group);
        if (options.Count <= 1)
        {
            return options[0];
        }

        var conditionText = group.Entries.Select(e => e.ConditionText).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
        if (string.IsNullOrWhiteSpace(conditionText))
        {
            return $"Any of ({options.Count})";
        }

        return SimplifyConditionTitle(conditionText);
    }

    private static string SimplifyConditionTitle(string text)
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

    private static string DedupEntryKey(ItemReqEntry entry)
    {
        var tpls = entry.TargetItemTpls.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
        return $"{entry.QuestId}|{entry.TraderName}|{entry.QuestTitle}|{entry.ObjectiveType}|{entry.ConditionText}|{entry.Quantity}|{(entry.FoundInRaid ? '1' : '0')}|{entry.TargetMatch}|{string.Join(',', tpls)}";
    }

    private static string KeyFor(ItemReqEntry entry)
    {
        var tpls = entry.TargetItemTpls.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
        return $"{(entry.FoundInRaid ? '1' : '0')}|{entry.TargetMatch}|{string.Join(',', tpls)}";
    }

    private static int SumQuantitiesWithoutDoubleCountingFindVsHandover(IGrouping<string, ItemReqEntry> group)
    {
        var hasHandIn = group.Any(e => IsHandInConditionType(e.ObjectiveType));
        return hasHandIn ? group.Where(e => IsHandInConditionType(e.ObjectiveType)).Sum(e => e.Quantity) : group.Sum(e => e.Quantity);
    }

    private static bool IsHandInConditionType(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && (value.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
               || value.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
               || value.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase));
}
