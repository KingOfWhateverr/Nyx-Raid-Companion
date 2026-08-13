using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardProgressGunsmithViewRenderer
{
    private const string GunsmithPrefix = "Gunsmith - ";
    private const string NumberedPartPrefix = "Gunsmith - Part ";

    internal static void Render(StringBuilder sb, RenderContext ctx)
    {
        if (ctx.Snapshot is null)
        {
            sb.Append("<p class=\"dim\">No snapshot available.</p>");
            return;
        }

        var quests = BuildQuestList(ctx.Snapshot, ctx.GlobalLocaleValue);
        if (quests.Count == 0)
        {
            sb.Append("<p class=\"dim\">No Gunsmith quests are available for this profile.</p>");
            return;
        }

        var questById = ctx.Snapshot.Traders
            .SelectMany(static trader => trader.Quests)
            .Where(static quest => !string.IsNullOrWhiteSpace(quest.QuestId))
            .GroupBy(static quest => quest.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.OrdinalIgnoreCase);
        var numberedCount = quests.Count(static quest => quest.PartNumber.HasValue);
        var specialCount = quests.Count - numberedCount;
        var firstQuestId = quests[0].Quest.QuestId;

        sb.Append("<section class=\"qbGunsmithSummary\" data-qb-gunsmith-summary=\"1\" data-quest-count=\"")
            .Append(quests.Count)
            .Append("\"><div class=\"qbGunsmithSummaryTop\"><div><div class=\"qbGunsmithSummaryTitle\">Series progress</div><div class=\"dim\">")
            .Append(numberedCount)
            .Append(" numbered builds");
        if (specialCount > 0)
        {
            sb.Append(" + ").Append(specialCount).Append(" special order").Append(specialCount == 1 ? string.Empty : "s");
        }

        sb.Append("</div></div><div class=\"qbGunsmithSummaryCount\" data-qb-gunsmith-summary-count=\"1\">0/")
            .Append(quests.Count)
            .Append("</div></div><div class=\"qbGunsmithSummaryProgress\"><div class=\"qbProgressBar\" role=\"progressbar\" aria-valuemin=\"0\" aria-valuemax=\"100\" aria-valuenow=\"0\"><div class=\"qbProgressBarFill\" style=\"width:0%\"></div></div><div class=\"qbGunsmithSummaryPercent\" data-qb-gunsmith-summary-percent=\"1\">0%</div></div></section>");

        sb.Append("<div class=\"qbQuestPane qbGunsmithPane\" data-qb-quest-pane=\"1\" data-qb-active-pane-key=\"")
            .Append(ctx.Html(firstQuestId))
            .Append("\"><div class=\"qbQuestPaneList\"><div class=\"qbQuestPaneListHeader\">Builds</div><div class=\"qbQuestPaneRows\">");

        foreach (var entry in quests)
        {
            AppendQuestRow(sb, ctx, entry, string.Equals(entry.Quest.QuestId, firstQuestId, StringComparison.OrdinalIgnoreCase));
        }

        sb.Append("</div></div><div class=\"qbQuestPaneInfo\"><div class=\"qbQuestPaneInfoInner\">");
        foreach (var entry in quests)
        {
            AppendQuestDetail(
                sb,
                ctx,
                entry,
                questById,
                string.Equals(entry.Quest.QuestId, firstQuestId, StringComparison.OrdinalIgnoreCase));
        }

        sb.Append("</div></div></div>");
    }

    internal static IReadOnlyList<GunsmithQuestViewModel> BuildQuestList(
        QuestTreeIndexResponseDto snapshot,
        Func<string, string?> globalLocaleValue)
    {
        var allQuestsById = snapshot.Traders
            .SelectMany(static trader => trader.Quests)
            .Where(static quest => !string.IsNullOrWhiteSpace(quest.QuestId))
            .GroupBy(static quest => quest.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.OrdinalIgnoreCase);
        var entriesById = snapshot.Traders
            .SelectMany(static trader => trader.Quests)
            .Select(quest =>
            {
                var title = QuestBoardViewModelShared.ResolveQuestDisplayName(
                    quest.QuestId,
                    quest.Title ?? quest.QuestName,
                    globalLocaleValue);
                var partNumber = TryParsePartNumber(title);
                return new GunsmithQuestViewModel(quest, title, partNumber, FlattenObjectives(quest.Objectives));
            })
            .Where(static entry => entry.Title.StartsWith(GunsmithPrefix, StringComparison.OrdinalIgnoreCase))
            .Where(static entry => !string.IsNullOrWhiteSpace(entry.Quest.QuestId))
            .GroupBy(static entry => entry.Quest.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.OrdinalIgnoreCase);

        return OrderByUnlock(entriesById, allQuestsById);
    }

    private static IReadOnlyList<GunsmithQuestViewModel> OrderByUnlock(
        IReadOnlyDictionary<string, GunsmithQuestViewModel> entriesById,
        IReadOnlyDictionary<string, QuestBranchDto> allQuestsById)
    {
        if (entriesById.Count == 0)
        {
            return Array.Empty<GunsmithQuestViewModel>();
        }

        var comparer = Comparer<string>.Create((leftId, rightId) =>
        {
            if (string.Equals(leftId, rightId, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var left = entriesById[leftId];
            var right = entriesById[rightId];
            var comparison = GetSortableLevel(left.Quest.MinLevel)
                .CompareTo(GetSortableLevel(right.Quest.MinLevel));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = (left.PartNumber ?? int.MaxValue).CompareTo(right.PartNumber ?? int.MaxValue);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = StringComparer.OrdinalIgnoreCase.Compare(left.Title, right.Title);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = StringComparer.OrdinalIgnoreCase.Compare(leftId, rightId);
            return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(leftId, rightId);
        });

        var candidateIds = entriesById.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var prerequisitesById = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var dependentsById = candidateIds.ToDictionary(
            static id => id,
            static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        foreach (var questId in candidateIds)
        {
            var prerequisites = FindGunsmithPrerequisites(
                questId,
                entriesById[questId].Quest.PrerequisiteQuestIds,
                candidateIds,
                allQuestsById);
            prerequisitesById[questId] = prerequisites;
            foreach (var prerequisiteId in prerequisites)
            {
                dependentsById[prerequisiteId].Add(questId);
            }
        }

        var remaining = candidateIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remainingPrerequisiteCount = prerequisitesById.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value.Count,
            StringComparer.OrdinalIgnoreCase);
        var ready = new SortedSet<string>(comparer);
        foreach (var questId in remaining)
        {
            if (remainingPrerequisiteCount[questId] == 0)
            {
                ready.Add(questId);
            }
        }

        var ordered = new List<GunsmithQuestViewModel>(entriesById.Count);
        while (remaining.Count > 0)
        {
            // Malformed or modded data can contain prerequisite cycles. Breaking a cycle by the same
            // display comparer keeps the result stable while allowing the rest of the graph to proceed.
            var nextId = ready.Count > 0
                ? ready.Min!
                : remaining.OrderBy(static id => id, comparer).First();
            ready.Remove(nextId);
            remaining.Remove(nextId);
            ordered.Add(entriesById[nextId]);

            foreach (var dependentId in dependentsById[nextId])
            {
                if (!remaining.Contains(dependentId))
                {
                    continue;
                }

                remainingPrerequisiteCount[dependentId]--;
                if (remainingPrerequisiteCount[dependentId] == 0)
                {
                    ready.Add(dependentId);
                }
            }
        }

        return ordered;
    }

    private static HashSet<string> FindGunsmithPrerequisites(
        string questId,
        IReadOnlyList<string>? directPrerequisiteIds,
        IReadOnlySet<string> candidateIds,
        IReadOnlyDictionary<string, QuestBranchDto> allQuestsById)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>((directPrerequisiteIds ?? Array.Empty<string>()).Reverse());
        while (pending.Count > 0)
        {
            var prerequisiteId = pending.Pop();
            if (string.IsNullOrWhiteSpace(prerequisiteId) || !visited.Add(prerequisiteId))
            {
                continue;
            }

            if (!string.Equals(prerequisiteId, questId, StringComparison.OrdinalIgnoreCase) && candidateIds.Contains(prerequisiteId))
            {
                result.Add(prerequisiteId);
            }

            if (!allQuestsById.TryGetValue(prerequisiteId, out var prerequisite))
            {
                continue;
            }

            foreach (var ancestorId in (prerequisite.PrerequisiteQuestIds ?? Array.Empty<string>()).Reverse())
            {
                pending.Push(ancestorId);
            }
        }

        return result;
    }

    private static int GetSortableLevel(int? effectiveMinLevel)
        => effectiveMinLevel ?? int.MaxValue;

    private static void AppendQuestRow(
        StringBuilder sb,
        RenderContext ctx,
        GunsmithQuestViewModel entry,
        bool isActive)
    {
        var quest = entry.Quest;
        var objectiveIds = string.Join(',', entry.Objectives.Select(static objective => objective.ObjectiveId));

        sb.Append("<button type=\"button\" class=\"qbQuestPaneRow qbGunsmithRow")
            .Append(isActive ? " active" : string.Empty)
            .Append("\" data-qb-quest-row=\"1\" data-qb-gunsmith-quest=\"1\" data-qb-pane-key=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\" data-quest-id=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\" data-objective-ids=\"")
            .Append(ctx.Html(objectiveIds))
            .Append("\"><div class=\"qbQuestPaneRowTop\"><div class=\"qbQuestPaneRowMain\"><div class=\"qbQuestPaneRowTitle\"><span>")
            .Append(ctx.Html(entry.Title))
            .Append("</span></div><div class=\"qbQuestPaneMinLevel\">Level ")
            .Append(quest.MinLevel?.ToString(CultureInfo.InvariantCulture) ?? "—")
            .Append("</div></div><div class=\"qbQuestPaneRowStatus\"><span class=\"qbQuestStatusDot is-status-inactive\" data-quest-id=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\"></span><span class=\"qbQuestStatusBadge qbQuestStatusLabel is-status-inactive\" data-quest-id=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\">Locked</span></div>");

        if (entry.Objectives.Count > 0)
        {
            sb.Append("<div class=\"qbQuestPaneMetaObjectives\">");
            foreach (var objective in entry.Objectives.Take(10))
            {
                sb.Append("<span class=\"qbQuestPaneMetaObjectiveState qbObjState\" data-objective-id=\"")
                    .Append(ctx.Html(objective.ObjectiveId))
                    .Append("\">·</span>");
            }

            sb.Append("</div>");
        }

        sb.Append("</div></button>");
    }

    private static void AppendQuestDetail(
        StringBuilder sb,
        RenderContext ctx,
        GunsmithQuestViewModel entry,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        bool isActive)
    {
        var quest = entry.Quest;
        var objectiveIds = string.Join(',', entry.Objectives.Select(static objective => objective.ObjectiveId));

        sb.Append("<section class=\"qbQuestPaneDetail qbGunsmithDetail")
            .Append(isActive ? " active" : string.Empty)
            .Append("\" data-qb-quest-detail=\"1\" data-qb-gunsmith-detail=\"1\" data-qb-pane-key=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\" data-quest-id=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\" data-objective-ids=\"")
            .Append(ctx.Html(objectiveIds))
            .Append("\"><div class=\"qbQuestPaneDetailHeader\"><div class=\"qbQuestPaneDetailHeadingLine\"><div class=\"qbQuestPaneDetailTitle\"><div class=\"name\">")
            .Append(ctx.Html(entry.Title))
            .Append("</div></div><div class=\"qbQuestPaneDetailMeta qbQuestPaneDetailMetaInline\"><span class=\"qbQuestStatusBadge qbQuestPaneDetailStatus is-status-inactive\" data-quest-id=\"")
            .Append(ctx.Html(quest.QuestId))
            .Append("\">Locked</span><span>Mechanic</span><span>Level ")
            .Append(quest.MinLevel?.ToString(CultureInfo.InvariantCulture) ?? "—")
            .Append("+</span><span class=\"mono qbQuestPaneDetailQuestId qbQuestIdCell\">")
            .Append(ctx.Html(quest.QuestId))
            .Append("</span></div></div><div class=\"qbQuestPaneDetailColumns\">");

        AppendPrerequisites(sb, ctx, quest, questById);
        AppendRewards(sb, ctx, quest.Rewards);

        sb.Append("</div></div><div class=\"qbQuestPaneDetailBody\"><div class=\"qbQuestPaneObjectiveSummary\" data-qb-gunsmith-objective-summary=\"1\">0 / ")
            .Append(entry.Objectives.Count)
            .Append(" complete</div><div class=\"qbQuestPaneObjectiveList\">");

        if (entry.Objectives.Count == 0)
        {
            sb.Append("<div class=\"dim\">No objective details are available.</div>");
        }
        else
        {
            for (var i = 0; i < entry.Objectives.Count; i++)
            {
                var objective = entry.Objectives[i];
                sb.Append("<div class=\"qbQuestPaneObjective\"><div class=\"qbQuestPaneObjectiveLine qbGunsmithObjectiveLine\"><span class=\"qbQuestConditionStatus\"><span class=\"qbObjState\" data-objective-id=\"")
                    .Append(ctx.Html(objective.ObjectiveId))
                    .Append("\">·</span></span><span class=\"qbGunsmithObjectiveNumber\">")
                    .Append(i + 1)
                    .Append(".</span><span class=\"qbQuestConditionDesc\">")
                    .Append(ctx.Html(ResolveObjectiveText(objective)))
                    .Append(" <span class=\"mono qbObjectiveIdCell\">")
                    .Append(ctx.Html(objective.ConditionId))
                    .Append("</span></span></div>");
                AppendWeaponAssemblyGuide(sb, ctx, objective.WeaponAssembly);
                sb.Append("</div>");
            }
        }

        sb.Append("</div></div></section>");
    }

    private static void AppendPrerequisites(
        StringBuilder sb,
        RenderContext ctx,
        QuestBranchDto quest,
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        sb.Append("<section class=\"qbQuestPaneInfoSection\"><h4 class=\"qbQuestPaneInfoSectionTitle\">Prerequisites</h4><ul class=\"qbQuestPaneInfoList\">");
        var prerequisites = quest.PrerequisiteQuestIds ?? Array.Empty<string>();
        if (prerequisites.Count == 0)
        {
            sb.Append("<li class=\"qbQuestPaneInfoItem\"><span class=\"mono\">(None)</span></li>");
        }
        else
        {
            foreach (var prerequisiteId in prerequisites.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var label = questById.TryGetValue(prerequisiteId, out var prerequisite)
                    ? QuestBoardViewModelShared.ResolveQuestDisplayName(
                        prerequisite.QuestId,
                        prerequisite.Title ?? prerequisite.QuestName,
                        ctx.GlobalLocaleValue)
                    : prerequisiteId;
                sb.Append("<li class=\"qbQuestPaneInfoItem\"><a class=\"qbQuestReference\" href=\"/questboard/?view=tree&amp;quest=")
                    .Append(ctx.Html(Uri.EscapeDataString(prerequisiteId)))
                    .Append("\">")
                    .Append(ctx.Html(label))
                    .Append("</a></li>");
            }
        }

        sb.Append("</ul></section>");
    }

    private static void AppendRewards(StringBuilder sb, RenderContext ctx, IReadOnlyList<QuestRewardDto> rewards)
    {
        var displayRewards = QuestBoardViewModelShared.BuildRewardDisplayModels(rewards, ctx.IsSpecialItemTpl);
        sb.Append("<section class=\"qbQuestPaneInfoSection\"><h4 class=\"qbQuestPaneInfoSectionTitle\">Rewards</h4><ul class=\"qbQuestPaneInfoList\">");
        if (displayRewards.Count == 0)
        {
            sb.Append("<li class=\"qbQuestPaneInfoItem\"><span class=\"mono\">(None)</span></li>");
        }
        else
        {
            foreach (var reward in displayRewards)
            {
                AppendReward(sb, ctx, reward);
            }
        }

        sb.Append("</ul></section>");
    }

    private static void AppendReward(StringBuilder sb, RenderContext ctx, QuestRewardDisplayModel reward)
    {
        sb.Append("<li class=\"qbQuestPaneInfoItem qbQuestPaneRewardItem qbRewardKind-")
            .Append(ctx.Html(reward.Kind.ToString()))
            .Append("\"><span class=\"qbQuestRewardBadge\">")
            .Append(ctx.Html(reward.BadgeText))
            .Append("</span>");
        if (!string.IsNullOrWhiteSpace(reward.Amount))
        {
            sb.Append("<span class=\"mono qbQuestRewardAmount\">").Append(ctx.Html(reward.Amount)).Append("</span>");
        }

        sb.Append("<span class=\"qbQuestRewardLabel\">");
        if (!string.IsNullOrWhiteSpace(reward.RelatedQuestId))
        {
            sb.Append("<a class=\"qbQuestReference\" href=\"/questboard/?view=tree&amp;quest=")
                .Append(ctx.Html(Uri.EscapeDataString(reward.RelatedQuestId)))
                .Append("\">")
                .Append(ctx.Html(reward.Label))
                .Append("</a>");
        }
        else
        {
            sb.Append(ctx.Html(reward.Label));
        }

        sb.Append("</span></li>");
    }

    private static void AppendWeaponAssemblyGuide(
        StringBuilder sb,
        RenderContext ctx,
        QuestWeaponAssemblyRequirementDto? requirement)
    {
        if (requirement is null)
        {
            return;
        }

        sb.Append("<section class=\"qbGunsmithGuide\"><h4 class=\"qbGunsmithGuideTitle\">Build specifications</h4><table class=\"qbGunsmithSpecTable\"><tbody>");
        if (requirement.TargetItemTpls.Count > 0)
        {
            sb.Append("<tr class=\"qbGunsmithWeapon\"><th scope=\"row\">Required weapon</th><td>")
                .Append(ctx.Html(string.Join(" or ", requirement.TargetItemTpls.Select(id => ResolveItemName(ctx, id)))))
                .Append("</td></tr>");
        }

        AppendNumericSpec(sb, ctx, "Durability", requirement.Durability, "%");
        AppendNumericSpec(sb, ctx, "Ergonomics", requirement.Ergonomics);
        AppendNumericSpec(sb, ctx, "Recoil", requirement.Recoil);
        AppendNumericSpec(sb, ctx, "Magazine capacity", requirement.MagazineCapacity, " rounds");
        AppendNumericSpec(sb, ctx, "Weight", requirement.Weight, " kg");

        if (IsAtMost(requirement.Width) && IsAtMost(requirement.Height))
        {
            sb.Append("<tr><th scope=\"row\">Maximum size</th><td>")
                .Append(ctx.Html(FormatNumber(requirement.Width!.Value)))
                .Append(" × ")
                .Append(ctx.Html(FormatNumber(requirement.Height!.Value)))
                .Append(" cells</td></tr>");
        }
        else
        {
            AppendNumericSpec(sb, ctx, "Width", requirement.Width, " cells");
            AppendNumericSpec(sb, ctx, "Height", requirement.Height, " cells");
        }

        AppendNumericSpec(sb, ctx, "Accuracy", requirement.BaseAccuracy);
        AppendNumericSpec(sb, ctx, "Effective distance", requirement.EffectiveDistance, " m");
        AppendNumericSpec(sb, ctx, "Muzzle velocity", requirement.MuzzleVelocity, " m/s");
        AppendNumericSpec(sb, ctx, "Empty tactical slots", requirement.EmptyTacticalSlot);

        foreach (var itemTpl in requirement.ContainsItemTpls)
        {
            AppendNamedSpec(sb, ctx, "Required component", ResolveItemName(ctx, itemTpl));
        }

        foreach (var categoryId in requirement.RequiredCategoryIds)
        {
            AppendNamedSpec(sb, ctx, "Required category", ResolveItemName(ctx, categoryId));
        }

        sb.Append("</tbody></table><p class=\"qbGunsmithGuideNote\">Specifications come from the active SPT quest database and include changes made by installed mods.</p></section>");
    }

    private static void AppendNumericSpec(
        StringBuilder sb,
        RenderContext ctx,
        string label,
        QuestNumericComparisonDto? comparison,
        string suffix = "")
    {
        if (comparison is null || comparison.Value <= 0)
        {
            return;
        }

        sb.Append("<tr><th scope=\"row\">").Append(ctx.Html(label)).Append("</th><td>")
            .Append(ctx.Html(FormatComparison(comparison)))
            .Append(ctx.Html(suffix))
            .Append("</td></tr>");
    }

    private static void AppendNamedSpec(StringBuilder sb, RenderContext ctx, string label, string value)
    {
        sb.Append("<tr><th scope=\"row\">").Append(ctx.Html(label)).Append("</th><td>")
            .Append(ctx.Html(value))
            .Append("</td></tr>");
    }

    private static string ResolveItemName(RenderContext ctx, string itemId)
    {
        return ctx.GlobalLocaleValue($"{itemId} Name")
            ?? ctx.GlobalLocaleValue($"{itemId} ShortName")
            ?? itemId;
    }

    private static bool IsAtMost(QuestNumericComparisonDto? comparison)
        => comparison is { Value: > 0 } && comparison.CompareMethod is "<=" or "<";

    private static string FormatComparison(QuestNumericComparisonDto comparison)
    {
        var qualifier = comparison.CompareMethod switch
        {
            ">=" => "At least ",
            ">" => "More than ",
            "<=" => "At most ",
            "<" => "Less than ",
            "==" or "=" => "Exactly ",
            _ => $"{comparison.CompareMethod} "
        };

        return qualifier + FormatNumber(comparison.Value);
    }

    private static string FormatNumber(double value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static IReadOnlyList<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
    {
        var objectives = new List<QuestConditionNodeDto>();
        foreach (var root in roots ?? Array.Empty<QuestConditionNodeDto>())
        {
            Visit(root, objectives);
        }

        return objectives;
    }

    private static void Visit(QuestConditionNodeDto node, ICollection<QuestConditionNodeDto> objectives)
    {
        if (node.Children is { Count: > 0 })
        {
            foreach (var child in node.Children)
            {
                Visit(child, objectives);
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(node.ObjectiveId))
        {
            objectives.Add(node);
        }
    }

    private static int? TryParsePartNumber(string title)
    {
        if (!title.StartsWith(NumberedPartPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var value = title[NumberedPartPrefix.Length..].Trim();
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var partNumber)
            ? partNumber
            : null;
    }

    private static string ResolveObjectiveText(QuestConditionNodeDto objective)
    {
        if (!string.IsNullOrWhiteSpace(objective.ConditionText))
        {
            return objective.ConditionText;
        }

        if (objective.RequiredCount.HasValue)
        {
            return $"Complete the requirement ({objective.RequiredCount.Value.ToString(CultureInfo.InvariantCulture)} required)";
        }

        return "Complete the objective";
    }

    internal sealed record GunsmithQuestViewModel(
        QuestBranchDto Quest,
        string Title,
        int? PartNumber,
        IReadOnlyList<QuestConditionNodeDto> Objectives);
}
