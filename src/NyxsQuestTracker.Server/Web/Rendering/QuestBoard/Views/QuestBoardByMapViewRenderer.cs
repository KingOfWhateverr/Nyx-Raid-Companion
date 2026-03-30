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
            AppendQuestDetail(sb, html, mapDisplayName, model.SectionLabels, model.Details[i], i == 0);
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

        sb.Append(" role='button' tabindex='0'>");
        sb.Append("<div class='qbQuestPaneRowTop'><div class='qbQuestPaneRowMain'><div class='qbQuestPaneRowTitle'>");
        sb.Append("<span class='qbQuestPaneTitleText'>").Append(html(quest.Title)).Append("</span>");
        if (quest.IsEventQuest)
        {
            sb.Append(" <span class='qbEventTag'>Event</span>");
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

    private static void AppendQuestDetail(
        StringBuilder sb,
        Func<string?, string> html,
        Func<string, string> mapDisplayName,
        QuestPaneSectionLabelsModel labels,
        QuestBoardByMapDetailModel detail,
        bool isActive)
    {
        sb.Append("<section class='qbQuestPaneDetail")
            .Append(isActive ? " active" : string.Empty);
        if (detail.IsBtrVariantFamilyMember)
        {
            sb.Append(" qbFamilyHidden");
        }

        sb.Append("' data-qb-quest-detail='1' data-qb-quest-row='1' data-qb-pane-key='")
            .Append(html(detail.PaneKey))
            .Append("' data-quest-id='")
            .Append(html(detail.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", detail.StatusQuestIds)))
            .Append("'");
        if (!string.IsNullOrWhiteSpace(detail.BtrVariantFamilyKey))
        {
            sb.Append(" data-qb-btr-family-key='").Append(html(detail.BtrVariantFamilyKey)).Append("'");
            sb.Append(" data-qb-btr-family-role='")
                .Append(detail.IsBtrVariantFamilySummary ? "summary" : detail.IsBtrVariantFamilyMember ? "member" : string.Empty)
                .Append("'");
        }

        sb.Append("'>");
        sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>").Append(html(detail.Title)).Append("</div></div>");
        sb.Append("<div class='qbQuestPaneDetailMeta'>");
        sb.Append("<span class='qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive' data-quest-id='")
            .Append(html(detail.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", detail.StatusQuestIds)))
            .Append("'>Locked</span>");
        sb.Append("<span class='qbQuestPaneDetailTrader'>Trader: ").Append(html(detail.TraderName)).Append("</span>");
        sb.Append("<span class='qbQuestPaneDetailLevel'>Level: ")
            .Append(detail.MinLevel.HasValue ? detail.MinLevel.Value.ToString(CultureInfo.InvariantCulture) : "—")
            .Append("+</span>");
        sb.Append("<span class='mono qbQuestPaneDetailQuestId qbQuestIdCell'>").Append(html(detail.QuestId)).Append("</span>");
        if (detail.IsEventQuest)
        {
            sb.Append("<span class='qbEventTag'>Event</span>");
        }

        if (!string.IsNullOrWhiteSpace(detail.StartDelay))
        {
            sb.Append("<span class='qbQuestPaneDetailDelay'>Start Delay: ").Append(html(detail.StartDelay)).Append("</span>");
        }

        sb.Append("</div><div class='qbQuestPaneDetailColumns'>");
        AppendQuestLinkColumn(sb, html, labels.Prerequisites, detail.PrerequisiteLabels);
        AppendQuestLinkColumn(sb, html, labels.Unlocks, detail.UnlockLabels);
        AppendObjectiveColumn(sb, html, labels.FailConditions, detail.FailConditions, isFailColumn: true);
        sb.Append("</div>");

        if (detail.StartingItems.Count > 0)
        {
            sb.Append("<div class='qbQuestPaneStartingItemsWrap'>");
            AppendRewardColumn(sb, html, labels.InitialEquipment, detail.StartingItems);
            sb.Append("</div>");
        }

        sb.Append("<div class='qbQuestPaneObjectiveSummary'>").Append(html(detail.ObjectiveProgressSummary)).Append("</div>");
        sb.Append("<div class='qbQuestPaneObjectiveList'>");
        foreach (var objective in detail.Objectives)
        {
            sb.Append("<div class='qbQuestPaneObjective");
            if (objective.IsOffMap)
            {
                sb.Append(" qbQuestPaneObjectiveOffMap");
            }

            sb.Append("'><div class='qbQuestPaneObjectiveLine'>");
            sb.Append("<span class='qbQuestConditionStatus'><span class='qbObjState' data-objective-id='")
                .Append(html(objective.ObjectiveId))
                .Append("'>·</span></span>");
            QuestBoardRenderHelpers.AppendObjectiveMapBadge(sb, html, objective.Map, mapDisplayName, "qbQuestConditionMapPane");
            sb.Append("<span class='qbObjectiveQuantity' data-objective-quantity='").Append(html(objective.ObjectiveId)).Append("'></span>");
            sb.Append("<span class='qbQuestConditionDesc'>");
            if (!string.IsNullOrWhiteSpace(objective.ObjectiveNumber))
            {
                sb.Append("<span class='dim'>").Append(objective.ObjectiveNumber).Append(".</span> ");
            }

            sb.Append(html(objective.Text));
            if (objective.IsOptional)
            {
                sb.Append(" <span class='dim'>(Optional)</span>");
            }

            if (!string.IsNullOrWhiteSpace(objective.ConditionId))
            {
                sb.Append(" <span class='mono qbObjectiveIdCell'>").Append(html(objective.ConditionId)).Append("</span>");
            }

            sb.Append("</span></div>");
            if (objective.ShowDividerAfter)
            {
                sb.Append("<div class='qbQuestPaneObjectiveDivider' aria-hidden='true'></div>");
            }

            sb.Append("</div>");
        }

        sb.Append("</div><div class='qbQuestPaneRewardsWrap'>");
        AppendRewardGroupsColumn(sb, html, labels.Rewards, detail.RewardGroups);
        sb.Append("</div></section>");
    }

    private static void AppendQuestLinkColumn(StringBuilder sb, Func<string?, string> html, string title, IReadOnlyList<string> labels)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4><ul class='qbQuestPaneInfoList'>");
        if (labels.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var label in labels)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>").Append(html(label)).Append("</li>");
            }
        }

        sb.Append("</ul></section>");
    }

    private static void AppendRewardColumn(StringBuilder sb, Func<string?, string> html, string title, IReadOnlyList<QuestRewardDisplayModel> rewards)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4><ul class='qbQuestPaneInfoList'>");
        if (rewards.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var reward in rewards)
            {
                sb.Append("<li class='qbQuestPaneInfoItem qbQuestPaneRewardItem qbRewardKind-")
                    .Append(html(reward.Kind.ToString()))
                    .Append("'>");
                sb.Append("<span class='qbQuestRewardBadge'>").Append(html(reward.BadgeText)).Append("</span>");
                sb.Append("<span class='mono qbQuestRewardAmount'>");
                if (!string.IsNullOrWhiteSpace(reward.Amount))
                {
                    sb.Append(html(reward.Amount));
                }
                else
                {
                    sb.Append("&#160;");
                }

                sb.Append("</span>");
                sb.Append("<span class='qbQuestRewardLabel'>").Append(html(reward.Label)).Append("</span>");
                sb.Append("</li>");
            }
        }

        sb.Append("</ul></section>");
    }

    private static void AppendRewardGroupsColumn(StringBuilder sb, Func<string?, string> html, string title, IReadOnlyList<QuestRewardDisplayGroupModel> rewardGroups)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        if (rewardGroups.Count == 0)
        {
            sb.Append("<ul class='qbQuestPaneInfoList'><li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li></ul>");
            sb.Append("</section>");
            return;
        }

        foreach (var group in rewardGroups)
        {
            if (!string.IsNullOrWhiteSpace(group.Heading))
            {
                sb.Append("<div class='qbQuestPaneRewardGroupTitle'>").Append(html(group.Heading)).Append("</div>");
            }

            sb.Append("<ul class='qbQuestPaneInfoList'>");
            if (group.Rewards.Count == 0)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
            }
            else
            {
                foreach (var reward in group.Rewards)
                {
                    sb.Append("<li class='qbQuestPaneInfoItem qbQuestPaneRewardItem qbRewardKind-")
                        .Append(html(reward.Kind.ToString()))
                        .Append("'>");
                    sb.Append("<span class='qbQuestRewardBadge'>").Append(html(reward.BadgeText)).Append("</span>");
                    sb.Append("<span class='mono qbQuestRewardAmount'>");
                    if (!string.IsNullOrWhiteSpace(reward.Amount))
                    {
                        sb.Append(html(reward.Amount));
                    }
                    else
                    {
                        sb.Append("&#160;");
                    }

                    sb.Append("</span>");
                    sb.Append("<span class='qbQuestRewardLabel'>").Append(html(reward.Label)).Append("</span>");
                    sb.Append("</li>");
                }
            }

            sb.Append("</ul>");
        }

        sb.Append("</section>");
    }


    private static void AppendObjectiveColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<QuestBoardObjectiveInfoModel> objectives,
        bool isFailColumn)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4><ul class='qbQuestPaneInfoList'>");
        if (objectives.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var objective in objectives)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>");
                if (!isFailColumn)
                {
                    sb.Append("<span class='qbQuestPaneInfoBadge'>").Append(html(objective.MapName)).Append("</span>");
                }

                if (!isFailColumn && !string.IsNullOrWhiteSpace(objective.QuestType))
                {
                    sb.Append("<span>").Append(html(objective.QuestType)).Append("</span>");
                }

                sb.Append("<span class='mono'>").Append(html(objective.Text)).Append("</span>");
                sb.Append("</li>");
            }
        }

        sb.Append("</ul></section>");
    }

}
