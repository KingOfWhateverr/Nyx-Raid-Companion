using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardItemsViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.Html);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(sb, rows, static value => HtmlEscaper.Encode(value));

    private static void RenderCore(
        StringBuilder sb,
        IReadOnlyList<Row> rows,
        Func<string?, string> html)
    {
        var entries = BuildEntries(rows);
        if (entries.Count == 0)
        {
            sb.Append("<section class=\"qbItemsWorkspace\"><h2>Required items</h2>");
            sb.Append("<div class=\"qbItemsEmptyState\"><strong>No required items found</strong><span>No item hand-ins matched the current quest catalog and visibility settings.</span></div></section>");
            return;
        }

        var groups = entries
            .GroupBy(KeyFor, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ItemReqGroup(
                Key: group.Key,
                FoundInRaid: group.First().FoundInRaid,
                TargetMatch: group.First().TargetMatch,
                TargetItemTpls: group.First().TargetItemTpls,
                TargetItemLabels: group.First().TargetItemLabels,
                DogtagLevel: group.First().DogtagLevel,
                MinDurability: group.First().MinDurability,
                MaxDurability: group.First().MaxDurability,
                IsEncoded: group.First().IsEncoded,
                TotalQuantity: SumRequiredQuantity(group),
                Entries: group.ToList()))
            .OrderBy(GroupTitleFor, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(static group => group.FoundInRaid)
            .ToList();

        var collectorItemCount = groups.Count(group => group.Entries.Any(IsCollectorEntry));
        AppendWorkspaceHeader(sb, collectorItemCount);

        sb.Append("<div class=\"qbItemsLayout\">");
        sb.Append("<section class=\"qbItemsList\" aria-label=\"Required item list\">");
        sb.Append("<div class=\"qbItemsListHeader\"><span>Required items</span><span class=\"qbItemsListCount\" data-qb-items-visible-count>")
            .Append(groups.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" shown</span></div>");
        sb.Append("<div id=\"qbItemsGroups\" class=\"qbItemsGroups\" role=\"listbox\" aria-label=\"Required items\">");

        for (var index = 0; index < groups.Count; index++)
        {
            AppendGroupRow(sb, html, groups[index], index, active: index == 0);
        }

        sb.Append("</div></section>");
        sb.Append("<section class=\"qbItemsInfo\" aria-label=\"Required item details\"><div id=\"qbItemsInfo\" class=\"qbItemsInfoInner\">");

        for (var index = 0; index < groups.Count; index++)
        {
            AppendDetail(sb, html, groups[index], index, active: index == 0);
        }

        sb.Append("</div></section></div></section>");
    }

    private static List<ItemReqEntry> BuildEntries(IReadOnlyList<Row> rows)
        => rows
            .SelectMany(row =>
            {
                var requirements = row.Objective.RequiredItems;
                if (requirements is null || requirements.Count == 0)
                {
                    return Enumerable.Empty<ItemReqEntry>();
                }

                return requirements
                    .Where(static requirement => requirement is not null
                                                 && requirement.TargetItemTpls.Count > 0
                                                 && requirement.Quantity > 0
                                                 && requirement.IsQuestItem != true)
                    .Select(requirement => new ItemReqEntry(
                        QuestId: row.Quest.QuestId ?? string.Empty,
                        TraderName: row.Trader.Name ?? "(Unknown trader)",
                        QuestTitle: row.Quest.Title ?? "(Unknown quest)",
                        ObjectiveId: row.Objective.ObjectiveId ?? string.Empty,
                        ObjectiveType: row.Objective.QuestType ?? string.Empty,
                        ConditionText: row.Objective.ConditionText ?? string.Empty,
                        FoundInRaid: requirement.FoundInRaid,
                        Quantity: requirement.Quantity,
                        TargetMatch: requirement.TargetMatch ?? string.Empty,
                        TargetItemTpls: requirement.TargetItemTpls,
                        TargetItemLabels: requirement.TargetItemLabels,
                        DogtagLevel: requirement.DogtagLevel,
                        MinDurability: requirement.MinDurability,
                        MaxDurability: requirement.MaxDurability,
                        IsEncoded: requirement.IsEncoded));
            })
            .DistinctBy(DedupEntryKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static void AppendWorkspaceHeader(StringBuilder sb, int collectorItemCount)
    {
        sb.Append("<section class=\"qbItemsWorkspace\" data-qb-items-workspace>");
        sb.Append("<div class=\"qbItemsHeading\"><div><h2>Required items</h2><p>Track quest hand-ins against the inventory of the selected profile.</p></div>");
        sb.Append("<div class=\"qbItemsSync\" id=\"qbItemsSync\" role=\"status\" aria-live=\"polite\">Loading inventory…</div></div>");
        sb.Append("<div class=\"qbItemsSummary\" aria-label=\"Required item summary\">");
        AppendSummaryMetric(sb, "Item types", "qbItemsSummaryTypes");
        AppendSummaryMetric(sb, "Ready", "qbItemsSummaryReady");
        AppendSummaryMetric(sb, "Requirement units left", "qbItemsSummaryRemaining");
        sb.Append("</div>");
        sb.Append("<div class=\"qbItemsToolbar\" role=\"search\">");
        sb.Append("<label class=\"qbItemsSearch\"><span>Search</span><input id=\"qbItemsSearch\" type=\"search\" autocomplete=\"off\" placeholder=\"Item, quest, or trader\"/></label>");
        sb.Append("<label><span>Scope</span><select id=\"qbItemsScope\"><option value=\"all\">All quests</option><option value=\"collector\"")
            .Append(collectorItemCount == 0 ? " disabled" : string.Empty)
            .Append(">Collector (")
            .Append(collectorItemCount.ToString(CultureInfo.InvariantCulture))
            .Append(")</option></select></label>");
        sb.Append("<label><span>Requirement</span><select id=\"qbItemsFirFilter\"><option value=\"all\">All items</option><option value=\"fir\">Found in raid</option><option value=\"standard\">No FiR requirement</option></select></label>");
        sb.Append("<label><span>Sort</span><select id=\"qbItemsSort\"><option value=\"remaining\">Most remaining</option><option value=\"name\">Item name</option><option value=\"quests\">Most quest uses</option></select></label>");
        sb.Append("<label class=\"qbItemsNeededToggle\"><input id=\"qbItemsNeededOnly\" type=\"checkbox\"/><span>Still needed only</span></label>");
        sb.Append("</div>");
        sb.Append("<div id=\"qbItemsFilterEmpty\" class=\"qbItemsEmptyState qbHidden\"><strong>No items match these filters</strong><span>Try a broader search or include already-ready items.</span></div>");
    }

    private static void AppendSummaryMetric(StringBuilder sb, string label, string id)
    {
        sb.Append("<div class=\"qbItemsSummaryMetric\"><span>")
            .Append(label)
            .Append("</span><strong id=\"")
            .Append(id)
            .Append("\">—</strong></div>");
    }

    private static void AppendGroupRow(
        StringBuilder sb,
        Func<string?, string> html,
        ItemReqGroup group,
        int index,
        bool active)
    {
        var usageEntries = SelectUsageEntries(group.Entries);
        var collectorEntries = SelectUsageEntries(group.Entries.Where(IsCollectorEntry));
        var required = usageEntries.Sum(static entry => (long)entry.Quantity);
        var collectorRequired = collectorEntries.Sum(static entry => (long)entry.Quantity);
        var title = GroupTitleFor(group);
        var templateIds = string.Join(',', group.TargetItemTpls.Where(static id => !string.IsNullOrWhiteSpace(id)).Select(static id => id.Trim()));
        var searchText = BuildSearchText(group, usageEntries);

        sb.Append("<div class=\"qbItemsGroupRow")
            .Append(active ? " active" : string.Empty)
            .Append("\" role=\"option\" tabindex=\"")
            .Append(active ? "0" : "-1")
            .Append("\" aria-selected=\"")
            .Append(active ? "true" : "false")
            .Append("\" aria-controls=\"qbItemsDetail-")
            .Append(index)
            .Append("\" data-qb-item-group=\"")
            .Append(index)
            .Append("\" data-qb-item-name=\"")
            .Append(html(title))
            .Append("\" data-qb-item-search=\"")
            .Append(html(searchText))
            .Append("\" data-qb-item-template-ids=\"")
            .Append(html(templateIds))
            .Append("\" data-qb-item-fir=\"")
            .Append(group.FoundInRaid ? "1" : "0")
            .Append('"');
        AppendQualifierAttributes(sb, group);
        sb.Append(" data-qb-item-collector=\"")
            .Append(collectorEntries.Count > 0 ? "1" : "0")
            .Append("\" data-qb-item-required-all=\"")
            .Append(required)
            .Append("\" data-qb-item-required-collector=\"")
            .Append(collectorRequired)
            .Append("\" data-qb-item-usages-all=\"")
            .Append(usageEntries.Count)
            .Append("\" data-qb-item-usages-collector=\"")
            .Append(collectorEntries.Count)
            .Append("\">");

        sb.Append("<div class=\"qbItemsGroupTop\"><div class=\"qbItemsGroupName\">")
            .Append(html(title))
            .Append("</div><div class=\"qbItemsChips\">");
        if (group.FoundInRaid)
        {
            sb.Append("<span class=\"qbItemsChip is-fir\">FiR</span>");
        }
        AppendQualifierChips(sb, group, compact: true);

        sb.Append("<span class=\"qbItemsChip\" data-qb-item-quest-count>")
            .Append(FormatUsageCount(usageEntries.Count))
            .Append("</span></div></div>");
        sb.Append("<div class=\"qbItemsGroupNumbers\"><span>Need <strong data-qb-item-required>")
            .Append(FormatQuantity(required))
            .Append("</strong></span><span>Owned <strong data-qb-item-owned>—</strong></span><span>Allocated <strong data-qb-item-allocated>—</strong></span><span>Left <strong data-qb-item-remaining>—</strong></span></div>");
        AppendInventoryBar(sb);
        sb.Append("</div>");
    }

    private static void AppendDetail(
        StringBuilder sb,
        Func<string?, string> html,
        ItemReqGroup group,
        int index,
        bool active)
    {
        var options = ItemOptionsFor(group);
        var title = GroupTitleFor(group);
        var usageEntries = SelectUsageEntries(group.Entries);
        var collectorEntries = SelectUsageEntries(group.Entries.Where(IsCollectorEntry));
        var required = usageEntries.Sum(static entry => (long)entry.Quantity);
        var collectorRequired = collectorEntries.Sum(static entry => (long)entry.Quantity);
        var templateIds = string.Join(',', group.TargetItemTpls.Where(static id => !string.IsNullOrWhiteSpace(id)).Select(static id => id.Trim()));

        sb.Append("<section id=\"qbItemsDetail-")
            .Append(index)
            .Append("\" class=\"qbItemsDetail")
            .Append(active ? " active" : string.Empty)
            .Append("\" data-qb-item-detail=\"")
            .Append(index)
            .Append("\" data-qb-item-template-ids=\"")
            .Append(html(templateIds))
            .Append("\" data-qb-item-fir=\"")
            .Append(group.FoundInRaid ? "1" : "0")
            .Append('"');
        AppendQualifierAttributes(sb, group);
        sb.Append(" data-qb-item-required-all=\"")
            .Append(required)
            .Append("\" data-qb-item-required-collector=\"")
            .Append(collectorRequired)
            .Append("\">");

        sb.Append("<div class=\"qbItemsDetailTitle\"><div><div class=\"name\">")
            .Append(html(title))
            .Append("</div><div class=\"qbItemsDetailSubtitle\" data-qb-item-detail-usage-count>")
            .Append(FormatUsageCount(usageEntries.Count))
            .Append("</div></div><div class=\"qbItemsChips\">");
        if (group.FoundInRaid)
        {
            sb.Append("<span class=\"qbItemsChip is-fir\">Found in raid required</span>");
        }
        else
        {
            sb.Append("<span class=\"qbItemsChip\">Any inventory status</span>");
        }
        AppendQualifierChips(sb, group, compact: false);

        sb.Append("</div></div>");

        if (options.Count > 1)
        {
            sb.Append("<div class=\"qbItemsAccepted\"><strong>Accepted items</strong><div class=\"anyof-list\">");
            foreach (var option in options)
            {
                sb.Append("<div class=\"anyof-item\">").Append(html(option)).Append("</div>");
            }
            sb.Append("</div></div>");
        }

        sb.Append("<div class=\"qbItemsInventoryMetrics\">");
        AppendInventoryMetric(sb, "Required", "required", FormatQuantity(required));
        AppendInventoryMetric(sb, "Qualified owned", "owned", "—");
        AppendInventoryMetric(sb, "Found in raid", "fir-owned", "—");
        AppendInventoryMetric(sb, "Allocated", "allocated", "—");
        AppendInventoryMetric(sb, "Remaining", "remaining", "—");
        sb.Append("</div>");
        sb.Append("<div class=\"qbItemsDetailInventoryBar\">");
        AppendInventoryBar(sb);
        sb.Append("</div>");
        sb.Append("<div class=\"qbItemsInventoryHint\" data-qb-item-inventory-hint>Reading the selected profile inventory…</div>");

        sb.Append("<div class=\"qbItemsUsageHeader\"><h3>Quest uses</h3><span data-qb-item-detail-usage-count>")
            .Append(FormatUsageCount(usageEntries.Count))
            .Append("</span></div>");
        sb.Append("<div class=\"qbItemsUsageEmpty qbHidden\" data-qb-item-usage-empty>No Collector requirement uses this item.</div>");
        sb.Append("<div class=\"qbItemsTableWrap\"><table class=\"qbItemSubTable\"><colgroup><col class=\"qbItemCol-qty\"/><col class=\"qbItemCol-quest\"/><col class=\"qbItemCol-trader\"/><col class=\"qbItemCol-fir\"/><col class=\"qbItemCol-progress\"/></colgroup><thead><tr><th>Need</th><th>Quest</th><th>Trader</th><th class=\"qbItemFirHead\">FiR?</th><th>Quest progress</th></tr></thead><tbody>");

        foreach (var entry in usageEntries)
        {
            AppendUsageRow(sb, html, entry);
        }

        sb.Append("</tbody></table></div></section>");
    }

    private static void AppendInventoryMetric(
        StringBuilder sb,
        string label,
        string metric,
        string initialValue)
    {
        sb.Append("<div class=\"qbItemsInventoryMetric\"><span>")
            .Append(label)
            .Append("</span><strong data-qb-item-metric=\"")
            .Append(metric)
            .Append("\">")
            .Append(initialValue)
            .Append("</strong></div>");
    }

    private static void AppendInventoryBar(StringBuilder sb)
    {
        sb.Append("<div class=\"qbItemInventoryProgress\"><div class=\"qbItemProgressBar\" role=\"progressbar\" aria-label=\"Inventory progress\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" data-qb-item-inventory-fill style=\"width:0%\"></div></div><span data-qb-item-inventory-percent>0%</span></div>");
    }

    private static void AppendUsageRow(
        StringBuilder sb,
        Func<string?, string> html,
        ItemReqEntry entry)
    {
        sb.Append("<tr data-qb-item-usage data-qb-item-collector=\"")
            .Append(IsCollectorEntry(entry) ? "1" : "0")
            .Append("\" data-qb-item-quest-id=\"")
            .Append(html(entry.QuestId))
            .Append("\" data-qb-item-objective-id=\"")
            .Append(html(entry.ObjectiveId))
            .Append("\" data-qb-item-objective-type=\"")
            .Append(html(entry.ObjectiveType))
            .Append("\" data-qb-item-quantity=\"")
            .Append(entry.Quantity)
            .Append("\"><td><span class=\"mono\" data-qb-item-usage-outstanding>")
            .Append(FormatQuantity(entry.Quantity))
            .Append("</span></td><td><div class=\"qbItemsQuestName\">")
            .Append(html(entry.QuestTitle))
            .Append("</div></td><td>")
            .Append(html(entry.TraderName))
            .Append("</td><td class=\"qbItemFirCell\">")
            .Append(entry.FoundInRaid ? "✓" : "—")
            .Append("</td><td><div class=\"qbItemProgressRow qbItemObjectiveProgress\" data-qb-item-objective-progress=\"1\" data-objective-id=\"")
            .Append(html(entry.ObjectiveId))
            .Append("\"><div class=\"qbItemProgressBar qbItemProgressBarObjective\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbItemProgressFill\" style=\"width:0%\"></div></div><span class=\"qbItemProgressPercent\" data-qb-item-objective-percent=\"1\">0%</span><span class=\"qbItemProgressCount\" data-qb-item-objective-count=\"1\">—</span></div></td></tr>");
    }

    private static void AppendQualifierAttributes(StringBuilder sb, ItemReqGroup group)
    {
        if (group.DogtagLevel is > 0)
        {
            sb.Append(" data-qb-item-dogtag-level=\"").Append(group.DogtagLevel.Value).Append('"');
        }

        if (group.MinDurability.HasValue)
        {
            sb.Append(" data-qb-item-min-durability=\"")
                .Append(group.MinDurability.Value.ToString("R", CultureInfo.InvariantCulture))
                .Append('"');
        }

        if (group.MaxDurability.HasValue)
        {
            sb.Append(" data-qb-item-max-durability=\"")
                .Append(group.MaxDurability.Value.ToString("R", CultureInfo.InvariantCulture))
                .Append('"');
        }

        if (group.IsEncoded == true)
        {
            sb.Append(" data-qb-item-encoded=\"1\"");
        }
    }

    private static void AppendQualifierChips(StringBuilder sb, ItemReqGroup group, bool compact)
    {
        if (group.DogtagLevel is > 0)
        {
            sb.Append("<span class=\"qbItemsChip is-qualified\">")
                .Append(compact ? "Lvl " : "Dogtag level ")
                .Append(group.DogtagLevel.Value)
                .Append("+</span>");
        }

        if (group.MinDurability.HasValue || group.MaxDurability.HasValue)
        {
            var min = group.MinDurability ?? 0;
            var max = group.MaxDurability ?? 100;
            sb.Append("<span class=\"qbItemsChip is-qualified\">")
                .Append(compact ? string.Empty : "Durability ")
                .Append(min.ToString("0.#", CultureInfo.InvariantCulture))
                .Append("–")
                .Append(max.ToString("0.#", CultureInfo.InvariantCulture))
                .Append("%</span>");
        }

        if (group.IsEncoded == true)
        {
            sb.Append("<span class=\"qbItemsChip is-qualified\">Encoded</span>");
        }
    }

    private static IReadOnlyList<ItemReqEntry> SelectUsageEntries(IEnumerable<ItemReqEntry> entries)
        => entries
            .GroupBy(static entry => entry.QuestId, StringComparer.OrdinalIgnoreCase)
            .SelectMany(questEntries => questEntries.Any(entry => IsHandInConditionType(entry.ObjectiveType))
                ? questEntries.Where(entry => IsHandInConditionType(entry.ObjectiveType))
                : questEntries)
            .OrderBy(static entry => entry.QuestTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static entry => entry.TraderName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static entry => entry.ObjectiveId, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool IsCollectorEntry(ItemReqEntry entry)
        => string.Equals(entry.QuestId, CollectorItemsFilter.CollectorQuestId, StringComparison.OrdinalIgnoreCase);

    private static int SumRequiredQuantity(IEnumerable<ItemReqEntry> entries)
    {
        var total = SelectUsageEntries(entries).Sum(static entry => (long)entry.Quantity);
        return total > int.MaxValue ? int.MaxValue : (int)total;
    }

    private static string BuildSearchText(ItemReqGroup group, IReadOnlyList<ItemReqEntry> usageEntries)
        => string.Join(' ', ItemOptionsFor(group)
                .Concat(usageEntries.SelectMany(static entry => new[] { entry.QuestTitle, entry.TraderName }))
                .Append(group.DogtagLevel is > 0 ? $"dogtag level {group.DogtagLevel}+" : string.Empty)
                .Append(group.MinDurability.HasValue || group.MaxDurability.HasValue ? "durability" : string.Empty)
                .Append(group.IsEncoded == true ? "encoded" : string.Empty)
                .Append(usageEntries.Any(IsCollectorEntry) ? "Collector" : string.Empty))
            .Trim()
            .ToLowerInvariant();

    private static string FormatUsageCount(int count)
        => string.Concat(count.ToString(CultureInfo.InvariantCulture), count == 1 ? " quest" : " quests");

    private static string FormatQuantity(long quantity)
        => quantity.ToString("N0", CultureInfo.InvariantCulture);

    private static IReadOnlyList<string> ItemOptionsFor(ItemReqGroup group)
    {
        if (group.TargetItemTpls.Count == 0)
        {
            return new[] { "(Unknown item)" };
        }

        return group.TargetItemLabels is not null && group.TargetItemLabels.Count == group.TargetItemTpls.Count
            ? group.TargetItemLabels
            : group.TargetItemTpls;
    }

    private static string GroupTitleFor(ItemReqGroup group)
    {
        var options = ItemOptionsFor(group);
        if (options.Count <= 1)
        {
            return options[0];
        }

        var conditionText = group.Entries
            .Select(static entry => entry.ConditionText)
            .FirstOrDefault(static text => !string.IsNullOrWhiteSpace(text));
        return string.IsNullOrWhiteSpace(conditionText)
            ? $"Any of ({options.Count})"
            : SimplifyConditionTitle(conditionText);
    }

    private static string SimplifyConditionTitle(string text)
    {
        var value = text.Trim();
        static bool TrimLeading(ref string source, string prefix)
        {
            if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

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
        var templateIds = entry.TargetItemTpls
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Select(static value => value.Trim())
            .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase);
        return $"{entry.QuestId}|{entry.TraderName}|{entry.QuestTitle}|{entry.ObjectiveType}|{entry.ConditionText}|{entry.Quantity}|{(entry.FoundInRaid ? '1' : '0')}|{entry.TargetMatch}|{QualifierKey(entry)}|{string.Join(',', templateIds)}";
    }

    private static string KeyFor(ItemReqEntry entry)
    {
        var templateIds = entry.TargetItemTpls
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Select(static value => value.Trim())
            .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase);
        return $"{(entry.FoundInRaid ? '1' : '0')}|{entry.TargetMatch}|{QualifierKey(entry)}|{string.Join(',', templateIds)}";
    }

    private static string QualifierKey(ItemReqEntry entry)
        => string.Concat(
            entry.DogtagLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            '|',
            entry.MinDurability?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
            '|',
            entry.MaxDurability?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty,
            '|',
            entry.IsEncoded == true ? "1" : "0");

    private static bool IsHandInConditionType(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && (value.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
               || value.Equals("HandOverItem", StringComparison.OrdinalIgnoreCase)
               || value.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
               || value.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase));
}
