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

        if (detail.IsModded)
        {
            sb.Append(" data-qb-modded='1'");
        }

        sb.Append(">\n");
        sb.Append("<div class='qbQuestPaneDetailHeader'>");
        sb.Append("<div class='qbQuestPaneDetailHeadingLine'><div class='qbQuestPaneDetailTitle'><div class='name'>").Append(html(detail.Title)).Append("</div></div>");
        sb.Append("<div class='qbQuestPaneDetailMeta qbQuestPaneDetailMetaInline'>");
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

        if (detail.IsModded)
        {
            sb.Append("<span class='qbModdedTag'>Modded</span>");
        }

        if (!string.IsNullOrWhiteSpace(detail.StartDelay))
        {
            sb.Append("<span class='qbQuestPaneDetailDelay'>Start Delay: ").Append(html(detail.StartDelay)).Append("</span>");
        }

        sb.Append("</div></div>");
        if (detail.Prerequisites.Count > 0)
        {
            sb.Append("<div class='qbQuestPaneDetailColumns qbQuestPaneDetailColumnsSingle'>");
            AppendQuestLinkColumn(sb, html, labels.Prerequisites, detail.Prerequisites);
            sb.Append("</div>");
        }

        if (detail.FailRuleGroups.Count > 0)
        {
            sb.Append("<div class='qbQuestPaneFailConditionsWrap'>");
            AppendFailRuleGroupsColumn(sb, html, labels.FailConditions, detail.FailRuleGroups);
            sb.Append("</div>");
        }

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

    private static void AppendQuestLinkColumn(StringBuilder sb, Func<string?, string> html, string title, IReadOnlyList<QuestReferenceDisplayModel> references)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4><ul class='qbQuestPaneInfoList'>");
        foreach (var reference in references)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'>");
            AppendQuestReference(sb, html, reference.Label, reference.QuestId);
            sb.Append("</li>");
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
                sb.Append("<span class='qbQuestRewardLabel qbQuestRewardLabelInline'>");
                AppendQuestReference(sb, html, reward.Label, reward.RelatedQuestId);
                sb.Append("</span>");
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
                sb.Append("<span class='qbQuestRewardLabel'>");
                AppendQuestReference(sb, html, reward.Label, reward.RelatedQuestId);
                sb.Append("</span>");
            }

            sb.Append("</li>");
        }
    }


    private static bool ShouldInlineRewardAmount(QuestRewardDisplayModel reward)
        => reward.Kind is QuestRewardPresentationKind.Item
            or QuestRewardPresentationKind.SpecialItem
            or QuestRewardPresentationKind.Achievement
            or QuestRewardPresentationKind.SkillExperience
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
        foreach (var group in failRuleGroups)
        {
            sb.Append("<ul class='qbQuestPaneInfoList qbQuestPaneFailGroupList'>");
            foreach (var rule in group.Rules)
            {
                sb.Append("<li class='qbQuestPaneInfoItem qbQuestPaneFailRuleItem'>");
                sb.Append("<span class='qbQuestPaneInfoBadge qbQuestPaneFailBadge qbQuestPaneFailBadgeTrigger'>").Append(html(rule.TriggerBadge)).Append("</span>");
                sb.Append("<span class='qbQuestPaneFailRulePrimary'>");
                AppendFailRuleText(sb, html, rule);
                sb.Append("</span>");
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

    private static void AppendFailRuleText(
        StringBuilder sb,
        Func<string?, string> html,
        QuestBoardFailRuleModel rule)
    {
        if (string.IsNullOrWhiteSpace(rule.RelatedQuestId) || string.IsNullOrWhiteSpace(rule.RelatedQuestLabel))
        {
            sb.Append(html(rule.PrimaryText));
            return;
        }

        var labelIndex = rule.PrimaryText.IndexOf(rule.RelatedQuestLabel, StringComparison.OrdinalIgnoreCase);
        if (labelIndex < 0)
        {
            sb.Append(html(rule.PrimaryText)).Append(" ");
            AppendQuestReference(sb, html, rule.RelatedQuestLabel, rule.RelatedQuestId);
            return;
        }

        sb.Append(html(rule.PrimaryText[..labelIndex]));
        AppendQuestReference(sb, html, rule.PrimaryText.Substring(labelIndex, rule.RelatedQuestLabel.Length), rule.RelatedQuestId);
        sb.Append(html(rule.PrimaryText[(labelIndex + rule.RelatedQuestLabel.Length)..]));
    }

    private static void AppendQuestReference(
        StringBuilder sb,
        Func<string?, string> html,
        string label,
        string? questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            sb.Append(html(label));
            return;
        }

        sb.Append("<a class='qbQuestReference' href='/questboard/?view=tree&amp;quest=")
            .Append(html(Uri.EscapeDataString(questId)))
            .Append("'>")
            .Append(html(label))
            .Append("</a>");
    }
}
