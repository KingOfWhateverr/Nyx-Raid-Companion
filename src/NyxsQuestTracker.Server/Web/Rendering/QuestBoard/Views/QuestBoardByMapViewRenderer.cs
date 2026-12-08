using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByMapViewRenderer
{
    private static readonly QuestBoardByMapViewModelBuilder Builder = new();

    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(
            sb,
            Builder.Build(ctx.Rows, ctx.AllRows, ctx.MapDisplayName, ctx.Map, ctx.GlobalLocaleValue, ctx.IsSpecialItemTpl),
            ctx.Html,
            ctx.MapDisplayName);

    internal static void Render(StringBuilder sb, List<Row> rows, List<Row> allRows, string? selectedMapFilter)
        => RenderCore(
            sb,
            Builder.Build(rows, allRows, QuestBoardRenderHelpers.MapDisplayName, selectedMapFilter, static _ => null, static _ => false),
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            QuestBoardRenderHelpers.MapDisplayName);

    private static void RenderCore(
        StringBuilder sb,
        QuestBoardByMapRenderModel model,
        Func<string?, string> html,
        Func<string, string> mapDisplayName)
    {
        if (model.RaidPrep is not null)
        {
            AppendRaidPrepCard(sb, html, model.RaidPrep);
        }

        sb.Append("<div class='qbQuestPane' data-qb-quest-pane='1'>");
        sb.Append("<div class='qbQuestPaneList'><div class='qbQuestPaneListHeader'>Quests</div><div class='qbQuestPaneRows'>");

        var questIndex = 0;
        foreach (var section in model.Sections)
        {
            sb.Append("<div class='qbQuestPaneSectionHeader' data-qb-quest-pane-section='1' data-section-key='")
                .Append(html(section.SectionKey))
                .Append("'>")
                .Append(html(section.SectionLabel))
                .Append("</div>");

            foreach (var quest in section.Quests)
            {
                AppendQuestListItem(sb, html, quest, questIndex == 0);
                questIndex++;
            }
        }

        sb.Append("</div></div><div class='qbQuestPaneInfo'><div class='qbQuestPaneInfoInner'>");
        for (var i = 0; i < model.Details.Count; i++)
        {
            QuestBoardQuestDetailRenderer.AppendQuestDetail(sb, html, mapDisplayName, model.SectionLabels, model.Details[i], i == 0);
        }

        sb.Append("</div></div></div>");
    }

    private static void AppendQuestListItem(
        StringBuilder sb,
        Func<string?, string> html,
        QuestBoardByMapQuestListItemModel quest,
        bool isActive)
    {
        sb.Append("<div class='qbQuestPaneRow")
            .Append(isActive ? " active" : string.Empty);
        if (quest.IsBtrVariantFamilyMember)
        {
            sb.Append(" qbFamilyHidden");
        }

        sb.Append("' data-qb-quest-row='1' data-qb-pane-key='")
            .Append(html(quest.PaneKey))
            .Append("' data-quest-id='")
            .Append(html(quest.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", quest.StatusQuestIds)))
            .Append("'");
        if (!string.IsNullOrWhiteSpace(quest.BtrVariantFamilyKey))
        {
            sb.Append(" data-qb-btr-family-key='").Append(html(quest.BtrVariantFamilyKey)).Append("'");
            sb.Append(" data-qb-btr-family-role='")
                .Append(quest.IsBtrVariantFamilySummary ? "summary" : quest.IsBtrVariantFamilyMember ? "member" : string.Empty)
                .Append("'");
        }

        if (quest.IsModded)
        {
            sb.Append(" data-qb-modded='1'");
        }

        sb.Append(" role='button' tabindex='0'>");
        sb.Append("<div class='qbQuestPaneRowTop'><div class='qbQuestPaneRowMain'><div class='qbQuestPaneRowTitle'>");
        sb.Append("<span class='qbQuestPaneTitleText'>").Append(html(quest.Title)).Append("</span>");
        if (quest.IsEventQuest)
        {
            sb.Append(" <span class='qbEventTag'>Event</span>");
        }

        if (quest.IsModded)
        {
            sb.Append(" <span class='qbModdedTag'>Modded</span>");
        }

        if (!string.IsNullOrWhiteSpace(quest.Side) && !string.Equals(quest.Side, "any", StringComparison.OrdinalIgnoreCase))
        {
            sb.Append(" <span class='badge'>").Append(html(quest.Side.ToUpperInvariant())).Append("</span>");
        }

        sb.Append("</div><div class='qbQuestPaneMetaLevelLine'><span class='qbQuestPaneMetaLevel'>")
            .Append(quest.MinLevel.HasValue ? $"Min Lv {quest.MinLevel.Value}+" : "Min Lv —")
            .Append("</span></div></div><div class='qbQuestPaneMetaPillRow'>");
        sb.Append("<span class='qbQuestPaneMetaTrader qbQuestPaneMetaPill'>").Append(html(quest.TraderName)).Append("</span>");
        sb.Append("<span class='qbQuestPaneMetaMap qbQuestPaneMetaPill'>").Append(html(quest.SectionLabel)).Append("</span>");
        sb.Append("</div><span class='qbQuestPaneMetaObjectives' aria-label='Objective status'>");
        foreach (var objectiveId in quest.ObjectiveIds)
        {
            sb.Append("<span class='qbObjState qbQuestPaneMetaObjectiveState'");
            if (!string.IsNullOrWhiteSpace(objectiveId))
            {
                sb.Append(" data-objective-id='").Append(html(objectiveId)).Append("'");
            }

            sb.Append(">·</span>");
        }

        sb.Append("</span><div class='qbQuestPaneRowStatus'>");
        sb.Append("<span class='qbQuestStatusBadge qbQuestStatusLabel is-status-inactive' data-quest-id='")
            .Append(html(quest.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", quest.StatusQuestIds)))
            .Append("'>Locked</span><span class='qbQuestStatusDot is-status-inactive' data-quest-id='")
            .Append(html(quest.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", quest.StatusQuestIds)))
            .Append("'></span></div></div></div>");
    }

    private static void AppendRaidPrepCard(
        StringBuilder sb,
        Func<string?, string> html,
        QuestBoardMapRaidPrepModel raidPrep)
    {
        sb.Append("<details class='qbRaidPrepCard' data-qb-raid-prep='1' data-map-id='")
            .Append(html(raidPrep.MapId))
            .Append("'>");
        sb.Append("<summary class='qbRaidPrepSummary'>");
        sb.Append("<span class='qbRaidPrepTitle'>Raid Prep: ").Append(html(raidPrep.MapLabel)).Append("</span>");
        sb.Append("<span class='qbRaidPrepCounts'>")
            .Append(raidPrep.QuestCount.ToString(CultureInfo.InvariantCulture))
            .Append(raidPrep.QuestCount == 1 ? " quest" : " quests");

        if (raidPrep.BringOrPlantItems.Count > 0)
        {
            sb.Append(" · ").Append(raidPrep.BringOrPlantItems.Count.ToString(CultureInfo.InvariantCulture)).Append(" bring/plant");
        }

        if (raidPrep.FindOrHandoverItems.Count > 0)
        {
            sb.Append(" · ").Append(raidPrep.FindOrHandoverItems.Count.ToString(CultureInfo.InvariantCulture)).Append(" find/handover");
        }

        if (raidPrep.SpecialConstraints.Count > 0)
        {
            sb.Append(" · ").Append(raidPrep.SpecialConstraints.Count.ToString(CultureInfo.InvariantCulture)).Append(" constraints");
        }

        sb.Append("</span></summary>");
        sb.Append("<div class='qbRaidPrepGrid'>");

        AppendRaidPrepItemSection(sb, html, "Bring / Plant", raidPrep.BringOrPlantItems);
        AppendRaidPrepItemSection(sb, html, "Find / Hand Over", raidPrep.FindOrHandoverItems);
        AppendRaidPrepConstraintSection(sb, html, "Keys &amp; Gear", raidPrep.SpecialConstraints);

        sb.Append("</div></details>");
    }

    private static void AppendRaidPrepItemSection(
        StringBuilder sb,
        Func<string?, string> html,
        string heading,
        IReadOnlyList<QuestBoardMapRaidPrepItemModel> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        sb.Append("<div class='qbRaidPrepSection'><div class='qbRaidPrepSectionTitle'>")
            .Append(heading)
            .Append("</div><ul class='qbRaidPrepList'>");

        foreach (var item in items)
        {
            sb.Append("<li class='qbRaidPrepItem'>");
            sb.Append("<span class='qbRaidPrepQty'>").Append(item.TotalCount.ToString(CultureInfo.InvariantCulture)).Append("x</span> ");
            sb.Append("<span class='qbRaidPrepLabel'>").Append(html(item.Label)).Append("</span>");
            if (item.FoundInRaidOnly)
            {
                sb.Append(" <span class='qbRaidPrepBadge'>FiR</span>");
            }

            if (item.IsQuestItem)
            {
                sb.Append(" <span class='qbRaidPrepBadge'>Quest Item</span>");
            }

            if (item.QuestTitles.Count > 0)
            {
                sb.Append(" <span class='dim'>(").Append(html(string.Join(", ", item.QuestTitles))).Append(")</span>");
            }

            sb.Append("</li>");
        }

        sb.Append("</ul></div>");
    }

    private static void AppendRaidPrepConstraintSection(
        StringBuilder sb,
        Func<string?, string> html,
        string heading,
        IReadOnlyList<QuestBoardMapRaidPrepConstraintModel> constraints)
    {
        if (constraints.Count == 0)
        {
            return;
        }

        sb.Append("<div class='qbRaidPrepSection'><div class='qbRaidPrepSectionTitle'>")
            .Append(heading)
            .Append("</div><ul class='qbRaidPrepList'>");

        foreach (var c in constraints)
        {
            sb.Append("<li class='qbRaidPrepItem'>");
            sb.Append("<span class='qbRaidPrepBadge'>").Append(html(c.Kind)).Append("</span> ");
            sb.Append("<span class='qbRaidPrepLabel'>").Append(html(c.Summary)).Append("</span>");
            if (c.QuestTitles.Count > 0)
            {
                sb.Append(" <span class='dim'>(").Append(html(string.Join(", ", c.QuestTitles))).Append(")</span>");
            }

            sb.Append("</li>");
        }

        sb.Append("</ul></div>");
    }
}
