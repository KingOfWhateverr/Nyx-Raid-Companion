using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardQuestDetailRenderer
{
    internal static void AppendQuestDetail(
        StringBuilder sb,
        Func<string?, string> html,
        Func<string, string> mapDisplayName,
        QuestPaneSectionLabelsModel labels,
        QuestBoardQuestDetailModel detail,
        bool isActive)
    {
        sb.Append("<section class='qbQuestPaneDetail")
            .Append(isActive ? " active" : string.Empty);
        if (detail.IsBtrVariantFamilyMember)
        {
            sb.Append(" qbFamilyHidden");
        }

        sb.Append("' data-qb-quest-detail='1' data-qb-pane-key='")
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

        sb.Append(">\n");
        sb.Append("<div class='qbQuestPaneDetailHeader'>");
        sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>").Append(html(detail.Title)).Append("</div></div>");
        sb.Append("<div class='qbQuestPaneDetailMeta'>");
        sb.Append("<span class='qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive' data-quest-id='")
            .Append(html(detail.QuestId))
            .Append("' data-quest-ids='")
            .Append(html(string.Join(",", detail.StatusQuestIds)))
            .Append("'>Locked</span>");
        sb.Append("<span class='qbQuestPaneDetailTrader'>Trader: ").Append(html(detail.TraderName)).Append("</span>");
        sb.Append("<span class='qbQuestPaneDetailLevel'>Level: ")
            .Append(detail.MinLevel.HasValue
                ? string.Concat(detail.MinLevel.Value.ToString(CultureInfo.InvariantCulture), "+")
                : "—")
            .Append("</span>");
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
        AppendFailRuleGroupsColumn(sb, html, labels.FailConditions, detail.FailRuleGroups);
        sb.Append("</div>");

        if (detail.StartingItems.Count > 0)
        {
            sb.Append("<div class='qbQuestPaneStartingItemsWrap'>");
            AppendRewardColumn(sb, html, labels.InitialEquipment, detail.StartingItems);
            sb.Append("</div>");
        }

        sb.Append("</div>");
        sb.Append("<div class='qbQuestPaneDetailBody'>");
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
        sb.Append("</div></div></section>");
    }

    internal static void AppendEmptyState(StringBuilder sb, Func<string?, string> html, string title, string message)
    {
        sb.Append("<section class='qbQuestPaneDetail qbQuestPaneDetailEmpty active' data-qb-quest-detail-empty='1'>");
        sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>").Append(html(title)).Append("</div></div>");
        sb.Append("<div class='dim'>").Append(html(message)).Append("</div></section>");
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
        AppendRewardItems(sb, html, rewards);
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
            AppendRewardItems(sb, html, group.Rewards);
            sb.Append("</ul>");
        }

        sb.Append("</section>");
    }

    private static void AppendRewardItems(StringBuilder sb, Func<string?, string> html, IReadOnlyList<QuestRewardDisplayModel> rewards)
    {
        if (rewards.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
            return;
        }

        foreach (var reward in rewards)
        {
            sb.Append("<li class='qbQuestPaneInfoItem qbQuestPaneRewardItem qbRewardKind-")
                .Append(html(reward.Kind.ToString()))
                .Append("'>");
            sb.Append("<span class='qbQuestRewardBadge'>").Append(html(reward.BadgeText)).Append("</span>");

            if (ShouldInlineRewardAmount(reward))
            {
                sb.Append("<span class='mono qbQuestRewardAmount qbQuestRewardAmountInline'>");
                if (!string.IsNullOrWhiteSpace(reward.Amount))
                {
                    sb.Append(html(reward.Amount));
                }
                else
                {
                    sb.Append("&#160;");
                }

                sb.Append("</span>");
                sb.Append("<span class='qbQuestRewardLabel qbQuestRewardLabelInline'>").Append(html(reward.Label)).Append("</span>");
            }
            else
            {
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
            }

            sb.Append("</li>");
        }
    }


    private static bool ShouldInlineRewardAmount(QuestRewardDisplayModel reward)
        => reward.Kind is QuestRewardPresentationKind.Item
            or QuestRewardPresentationKind.SpecialItem
            or QuestRewardPresentationKind.Achievement
            or QuestRewardPresentationKind.Unlock
            or QuestRewardPresentationKind.QuestUnlock
            or QuestRewardPresentationKind.TraderUnlock
            or QuestRewardPresentationKind.Other
            or QuestRewardPresentationKind.Service;

    private static void AppendFailRuleGroupsColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<QuestBoardFailRuleGroupModel> failRuleGroups)
    {
        sb.Append("<section class='qbQuestPaneInfoSection qbQuestPaneFailSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        if (failRuleGroups.Count == 0)
        {
            sb.Append("<ul class='qbQuestPaneInfoList'><li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li></ul>");
            sb.Append("</section>");
            return;
        }

        foreach (var group in failRuleGroups)
        {
            if (!string.IsNullOrWhiteSpace(group.Heading))
            {
                sb.Append("<div class='qbQuestPaneFailGroupTitle'>").Append(html(group.Heading)).Append("</div>");
            }

            sb.Append("<ul class='qbQuestPaneInfoList qbQuestPaneFailGroupList'>");
            foreach (var rule in group.Rules)
            {
                sb.Append("<li class='qbQuestPaneInfoItem qbQuestPaneFailRuleItem'>");
                sb.Append("<div class='qbQuestPaneFailRuleBadges'>");
                sb.Append("<span class='qbQuestPaneInfoBadge qbQuestPaneFailBadge qbQuestPaneFailBadgeTrigger'>").Append(html(rule.TriggerBadge)).Append("</span>");
                sb.Append("<span class='qbQuestPaneInfoBadge qbQuestPaneFailBadge qbQuestPaneFailBadgeEffect'>").Append(html(rule.EffectBadge)).Append("</span>");
                sb.Append("</div>");
                sb.Append("<div class='qbQuestPaneFailRulePrimary'>").Append(html(rule.PrimaryText)).Append("</div>");
                if (!string.IsNullOrWhiteSpace(rule.MetaText))
                {
                    sb.Append("<div class='qbQuestPaneFailRuleMeta'>").Append(html(rule.MetaText)).Append("</div>");
                }

                sb.Append("</li>");
            }
            sb.Append("</ul>");
        }

        sb.Append("</section>");
    }
}
