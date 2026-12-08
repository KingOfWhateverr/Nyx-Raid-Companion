using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByTraderViewRenderer
{
    private static readonly QuestBoardByTraderViewModelBuilder Builder = new();

    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(
            sb,
            Builder.Build(ctx.Rows, ctx.MapDisplayName, ctx.GlobalLocaleValue, ctx.IsSpecialItemTpl),
            ctx.Html,
            ctx.MapDisplayName);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(
            sb,
            Builder.Build(rows, QuestBoardRenderHelpers.MapDisplayName, static _ => null, static _ => false),
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            QuestBoardRenderHelpers.MapDisplayName);

    private static void RenderCore(
        StringBuilder sb,
        QuestBoardByTraderRenderModel model,
        Func<string?, string> html,
        Func<string, string> mapDisplayName)
    {
        sb.Append("<div class='qbQuestPane' data-qb-quest-pane='1'>");
        sb.Append("<div class='qbQuestPaneList'>");
        sb.Append("<div class='qbQuestPaneListHeader'>Quests</div>");
        sb.Append("<div class='qbQuestPaneRows'>");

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
        QuestBoardByTraderQuestListItemModel quest,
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
        sb.Append("<span class='qbQuestPaneMetaMap qbQuestPaneMetaPill'>").Append(html(quest.MapLabel)).Append("</span>");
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
}
