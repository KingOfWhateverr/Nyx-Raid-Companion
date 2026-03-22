using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal sealed class QuestBoardByTraderViewRenderer
{
    internal static void Render(StringBuilder sb, RenderContext ctx)
        => RenderCore(sb, ctx.Rows, ctx.Html, ctx.MapDisplayName);

    internal static void Render(StringBuilder sb, List<Row> rows)
        => RenderCore(
            sb,
            rows,
            static v => NyxsQuestTracker.Server.Web.Rendering.HtmlEscaper.Encode(v),
            QuestBoardRenderHelpers.MapDisplayName);

    private static void RenderCore(
        StringBuilder sb,
        IReadOnlyList<Row> rows,
        Func<string?, string> html,
        Func<string, string> mapDisplayName)
    {
        var questById = rows
            .Where(r => r.Quest?.QuestId is not null)
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.First().Quest)
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

        var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in questById.Keys)
        {
            dependentsByQuestId[id] = new List<string>();
        }

        foreach (var q in questById.Values)
        {
            foreach (var p in q.PrerequisiteQuestIds ?? Array.Empty<string>())
            {
                if (!questById.ContainsKey(p))
                {
                    continue;
                }

                dependentsByQuestId[p].Add(q.QuestId);
            }
        }

        var orderedRows = rows.OrderBy(r => r.Order).ToList();
        var questOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var order = 0;
        foreach (var r in orderedRows)
        {
            var id = r.Quest.QuestId ?? string.Empty;
            if (id.Length == 0)
            {
                continue;
            }

            if (!questOrder.ContainsKey(id))
            {
                questOrder[id] = order++;
            }
        }

        var questGroups = orderedRows
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => questOrder.TryGetValue(g.Key, out var i) ? i : int.MaxValue)
            .ToList();

        sb.Append("<div class='qbQuestPane' data-qb-quest-pane='1'>");
        sb.Append("<div class='qbQuestPaneList'>");
        sb.Append("<div class='qbQuestPaneListHeader'>Quests</div>");
        sb.Append("<div class='qbQuestPaneRows'>");

        var questIndex = 0;
        string? activeSectionKey = null;
        foreach (var qg in questGroups)
        {
            var first = qg.FirstOrDefault();
            var questId = first?.Quest.QuestId ?? string.Empty;
            var questTitle = first?.Quest.Title ?? "(Unknown quest)";
            var minLevel = first?.Quest.MinLevel;
            var side = first?.Quest.RequiredSide;
            var traderName = first?.Trader.Name ?? "(Unknown trader)";
            var objectiveRows = qg.OrderBy(r => r.Order).ToList();
            var questMapName = QuestBoardRenderHelpers.GetQuestMapSummaryLabel(objectiveRows.Select(r => r.Objective), mapDisplayName);
            var sectionKey = first?.Trader.TraderId ?? string.Empty;

            if (!string.Equals(activeSectionKey, sectionKey, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append("<div class='qbQuestPaneSectionHeader' data-qb-quest-pane-section='1' data-section-key='")
                    .Append(html(sectionKey))
                    .Append("'>")
                    .Append(html(traderName))
                    .Append("</div>");
                activeSectionKey = sectionKey;
            }

            sb.Append("<div class='qbQuestPaneRow")
                .Append(questIndex == 0 ? " active" : string.Empty)
                .Append("' data-qb-quest-row='1' data-qb-pane-key='")
                .Append(html(questId))
                .Append("' data-quest-id='")
                .Append(html(questId))
                .Append("' role='button' tabindex='0'>");
            sb.Append("<div class='qbQuestPaneRowTop'>");
            sb.Append("<div class='qbQuestPaneRowMain'>");
            sb.Append("<div class='qbQuestPaneRowTitle'>");
            sb.Append("<span class='qbQuestPaneTitleText'>")
                .Append(html(questTitle))
                .Append("</span>");

            if (QuestBoardRenderHelpers.IsEventQuest(questId))
            {
                sb.Append(" <span class='qbEventTag'>Event</span>");
            }

            if (!string.IsNullOrWhiteSpace(side) && !string.Equals(side, "any", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(" <span class='badge'>").Append(html(side.ToUpperInvariant())).Append("</span>");
            }
            sb.Append("</div>");
            sb.Append("<div class='qbQuestPaneMetaLevelLine'><span class='qbQuestPaneMetaLevel'>")
                .Append(minLevel.HasValue ? $"Min Lv {minLevel.Value}+" : "Min Lv —")
                .Append("</span></div>");
            sb.Append("</div>");
            sb.Append("<div class='qbQuestPaneMetaPillRow'>");
            sb.Append("<span class='qbQuestPaneMetaTrader qbQuestPaneMetaPill'>").Append(html(traderName)).Append("</span>");
            sb.Append("<span class='qbQuestPaneMetaMap qbQuestPaneMetaPill'>").Append(html(questMapName)).Append("</span>");
            sb.Append("</div>");
            sb.Append("<span class='qbQuestPaneMetaObjectives' aria-label='Objective status'>");
            foreach (var objectiveRow in objectiveRows)
            {
                var objectiveId = objectiveRow.Objective.ObjectiveId ?? string.Empty;
                sb.Append("<span class='qbObjState qbQuestPaneMetaObjectiveState'");
                if (!string.IsNullOrWhiteSpace(objectiveId))
                {
                    sb.Append(" data-objective-id='").Append(html(objectiveId)).Append("'");
                }

                sb.Append(">·</span>");
            }

            sb.Append("</span>");
            sb.Append("<div class='qbQuestPaneRowStatus'>");
            sb.Append("<span class='qbQuestStatusBadge qbQuestStatusLabel is-status-inactive' data-quest-id='")
                .Append(html(questId))
                .Append("'>Locked</span><span class='qbQuestStatusDot is-status-inactive' data-quest-id='")
                .Append(html(questId))
                .Append("'></span>");
            sb.Append("</div>");
            sb.Append("</div>");
            sb.Append("</div>");
            questIndex++;
        }

        sb.Append("</div>");
        sb.Append("</div>");
        sb.Append("<div class='qbQuestPaneInfo'><div class='qbQuestPaneInfoInner'>");

        questIndex = 0;
        foreach (var qg in questGroups)
        {
            var first = qg.FirstOrDefault();
            var quest = first?.Quest;
            var questId = quest?.QuestId ?? string.Empty;
            var questTitle = quest?.Title ?? "(Unknown quest)";
            var minLevel = quest?.MinLevel;
            var traderName = first?.Trader.Name ?? "(Unknown trader)";

            var prereqIds = (quest?.PrerequisiteQuestIds ?? Array.Empty<string>())
                .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var dependentIds = dependentsByQuestId.TryGetValue(questId, out var dependentList)
                ? dependentList
                    .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
                    .OrderBy(id => questById[id].Title ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                    .ToList()
                : new List<string>();

            var failObjectives = FlattenObjectives(quest?.FailConditions).ToList();

            sb.Append("<section class='qbQuestPaneDetail")
                .Append(questIndex == 0 ? " active" : string.Empty)
                .Append("' data-qb-quest-detail='1' data-qb-quest-row='1' data-qb-pane-key='")
                .Append(html(questId))
                .Append("' data-quest-id='")
                .Append(html(questId))
                .Append("'>");
            sb.Append("<div class='qbQuestPaneDetailTitle'><div class='name'>")
                .Append(html(questTitle))
                .Append("</div></div>");
            sb.Append("<div class='qbQuestPaneDetailMeta'>");
            sb.Append("<span class='qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive' data-quest-id='")
                .Append(html(questId))
                .Append("'>Locked</span>");
            sb.Append("<span class='qbQuestPaneDetailTrader'>Trader: ").Append(html(traderName)).Append("</span>");
            sb.Append("<span class='qbQuestPaneDetailLevel'>Level: ")
                .Append(minLevel.HasValue ? minLevel.Value.ToString(CultureInfo.InvariantCulture) : "—")
                .Append("+</span>");
            sb.Append("<span class='mono qbQuestPaneDetailQuestId qbQuestIdCell'>")
                .Append(html(questId))
                .Append("</span>");
            if (QuestBoardRenderHelpers.IsEventQuest(questId))
            {
                sb.Append("<span class='qbEventTag'>Event</span>");
            }

            var startDelay = QuestBoardRenderHelpers.FormatStartDelay(quest?.AcceptDelaySecondsMin, quest?.AcceptDelaySecondsMax);
            if (!string.IsNullOrWhiteSpace(startDelay))
            {
                sb.Append("<span class='qbQuestPaneDetailDelay'>Start Delay: ").Append(html(startDelay)).Append("</span>");
            }
            sb.Append("</div>");

            sb.Append("<div class='qbQuestPaneDetailColumns'>");
            AppendQuestLinkColumn(sb, html, "Prerequisites", prereqIds, questById);
            AppendQuestLinkColumn(sb, html, "Unlocks", dependentIds, questById);
            AppendObjectiveColumn(sb, html, "Fail Conditions", failObjectives, isFailColumn: true);
            sb.Append("</div>");

            if (quest?.StartingItems is { Count: > 0 })
            {
                sb.Append("<div class='qbQuestPaneStartingItemsWrap'>");
                AppendRewardColumn(sb, html, "Initial Equipment", quest.StartingItems);
                sb.Append("</div>");
            }

            sb.Append("<div class='qbQuestPaneObjectiveList'>");
            foreach (var r in qg.OrderBy(r => r.Order))
            {
                var objectiveId = r.Objective.ObjectiveId ?? string.Empty;
                var conditionId = r.Objective.ConditionId ?? string.Empty;

                sb.Append("<div class='qbQuestPaneObjective'>");
                sb.Append("<div class='qbQuestPaneObjectiveLine'>");
                sb.Append("<span class='qbQuestConditionStatus'><span class='qbObjState' data-objective-id='")
                    .Append(html(objectiveId))
                    .Append("'>·</span></span>");
                QuestBoardRenderHelpers.AppendObjectiveMapBadge(sb, html, r.Objective.Map, mapDisplayName, "qbQuestConditionMapPane");
                sb.Append("<span class='qbObjectiveQuantity' data-objective-quantity='")
                    .Append(html(objectiveId))
                    .Append("'></span>");
                sb.Append("<span class='qbQuestConditionDesc'>");

                if (!string.IsNullOrWhiteSpace(r.ObjectiveNumber))
                {
                    sb.Append("<span class='dim'>")
                        .Append(r.ObjectiveNumber)
                        .Append(".</span> ");
                }

                sb.Append(html(r.Objective.ConditionText ?? "(No description)"));
                if (r.IsOptional)
                {
                    sb.Append(" <span class='dim'>(Optional)</span>");
                }

                if (!string.IsNullOrWhiteSpace(conditionId))
                {
                    sb.Append(" <span class='mono qbObjectiveIdCell'>").Append(html(conditionId)).Append("</span>");
                }

                sb.Append("</span>");
                sb.Append("</div>");
                sb.Append("</div>");
            }

            sb.Append("</div>");
            sb.Append("<div class='qbQuestPaneRewardsWrap'>");
            AppendRewardColumn(sb, html, quest?.Rewards);
            sb.Append("</div>");
            sb.Append("</section>");
            questIndex++;
        }

        sb.Append("</div></div>");
        sb.Append("</div>");
    }

    private static void AppendQuestLinkColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<string> questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (questIds.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var questId in questIds)
            {
                var label = questById.TryGetValue(questId, out var quest) ? quest.Title : "(Unknown quest)";
                sb.Append("<li class='qbQuestPaneInfoItem'>").Append(html(label)).Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }

    private static void AppendRewardColumn(StringBuilder sb, Func<string?, string> html, IReadOnlyList<QuestRewardDto>? rewards)
    {
        AppendRewardColumn(sb, html, "Rewards", rewards);
    }

    private static void AppendRewardColumn(StringBuilder sb, Func<string?, string> html, string title, IReadOnlyList<QuestRewardDto>? rewards)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (rewards is null || rewards.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var reward in rewards)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>");
                var rewardLabel = reward.Label ?? string.Empty;
                var displayAmount = reward.Amount is not null ? reward.Amount.Value.ToString(CultureInfo.InvariantCulture) : null;

                if (string.IsNullOrWhiteSpace(displayAmount))
                {
                    displayAmount = TryExtractTraderRepAmount(rewardLabel);
                    if (!string.IsNullOrWhiteSpace(displayAmount))
                    {
                        rewardLabel = RemoveTraderRepAmount(rewardLabel);
                    }
                }

                if (!string.IsNullOrWhiteSpace(displayAmount))
                {
                    sb.Append("<span class='mono'>").Append(html(displayAmount)).Append("</span>");
                }

                sb.Append("<span>").Append(html(rewardLabel)).Append("</span>");

                sb.Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }


    private static string? TryExtractTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return null;
        }

        var suffix = label[(markerIndex + 5)..].Trim();
        return suffix.Length == 0 ? null : suffix;
    }

    private static string RemoveTraderRepAmount(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return string.Empty;
        }

        var markerIndex = label.IndexOf(" Rep ", StringComparison.OrdinalIgnoreCase);
        if (markerIndex < 0)
        {
            return label;
        }

        return label[..(markerIndex + 4)].TrimEnd();
    }

    private static void AppendObjectiveColumn(
        StringBuilder sb,
        Func<string?, string> html,
        string title,
        IReadOnlyList<QuestConditionNodeDto> objectives,
        bool isFailColumn)
    {
        sb.Append("<section class='qbQuestPaneInfoSection'>");
        sb.Append("<h4 class='qbQuestPaneInfoSectionTitle'>").Append(html(title)).Append("</h4>");
        sb.Append("<ul class='qbQuestPaneInfoList'>");

        if (objectives.Count == 0)
        {
            sb.Append("<li class='qbQuestPaneInfoItem'><span class='mono'>(None)</span></li>");
        }
        else
        {
            foreach (var objective in objectives)
            {
                sb.Append("<li class='qbQuestPaneInfoItem'>");
                // Fail conditions are not map-scoped; suppress map badges to avoid noisy "No Location".
                if (!isFailColumn)
                {
                    sb.Append("<span class='qbQuestPaneInfoBadge'>")
                        .Append(html(ResolveObjectiveMapName(objective.Map)))
                        .Append("</span>");
                }

                if (!isFailColumn && !string.IsNullOrWhiteSpace(objective.QuestType))
                {
                    sb.Append("<span>").Append(html(objective.QuestType)).Append("</span>");
                }

                sb.Append("<span class='mono'>")
                    .Append(html(objective.ConditionText ?? "(No description)"))
                    .Append("</span>");
                sb.Append("</li>");
            }
        }

        sb.Append("</ul>");
        sb.Append("</section>");
    }

    private static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        if (roots is null || roots.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;

            if (n.Children is null || n.Children.Count == 0)
            {
                continue;
            }

            for (var i = n.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(n.Children[i]);
            }
        }
    }

    private static string ResolveObjectiveMapName(MapRefDto? map)
    {
        if (map is null)
        {
            return "No Location";
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var names = map.Names is not null && map.Names.Count == map.Ids.Count
                ? map.Names
                : map.Ids;
            return string.Join("\n", names.Where(n => !string.IsNullOrWhiteSpace(n)));
        }

        if (!string.IsNullOrWhiteSpace(map.Name))
        {
            return map.Name!;
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return map.Id!;
        }

        return "No Location";
    }
}
