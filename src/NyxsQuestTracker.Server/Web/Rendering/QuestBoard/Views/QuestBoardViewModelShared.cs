using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardViewModelShared
{
    internal static Dictionary<string, QuestBranchDto> BuildQuestById(IEnumerable<Row> rows)
        => rows
            .Where(r => r.Quest?.QuestId is not null)
            .GroupBy(r => r.Quest.QuestId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => g.First().Quest)
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, QuestBranchDto> BuildQuestById(IEnumerable<QuestBranchDto> quests)
    {
        var questById = new Dictionary<string, QuestBranchDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in quests)
        {
            var questId = quest.QuestId;
            if (string.IsNullOrWhiteSpace(questId) || questById.ContainsKey(questId))
            {
                continue;
            }

            questById[questId] = quest;
        }

        return questById;
    }

    internal static Dictionary<string, List<string>> BuildDependentsByQuestId(
        IReadOnlyDictionary<string, QuestBranchDto> questById)
    {
        var dependentsByQuestId = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in questById.Keys)
        {
            dependentsByQuestId[id] = new List<string>();
        }

        foreach (var quest in questById.Values)
        {
            foreach (var prerequisiteId in quest.PrerequisiteQuestIds ?? Array.Empty<string>())
            {
                if (!questById.ContainsKey(prerequisiteId))
                {
                    continue;
                }

                dependentsByQuestId[prerequisiteId].Add(quest.QuestId);
            }
        }

        return dependentsByQuestId;
    }

    internal static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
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
            var node = stack.Pop();
            yield return node;

            if (node.Children is null || node.Children.Count == 0)
            {
                continue;
            }

            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(node.Children[i]);
            }
        }
    }

    internal static IReadOnlyList<QuestReferenceDisplayModel> ResolvePrerequisiteLabels(
        QuestBranchDto quest,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
        => QuestPrerequisiteDisplayBuilder.ResolvePrerequisiteLabels(quest, questById, globalLocaleValue);

    internal static IReadOnlyList<QuestRewardDisplayModel> BuildDependentUnlockRewards(
        string questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        Func<string, string?> globalLocaleValue)
        => QuestRewardDisplayBuilder.BuildDependentUnlockRewards(questId, questById, dependentsByQuestId, globalLocaleValue);

    internal static IReadOnlyList<QuestBoardFailRuleGroupModel> BuildFailRuleGroups(
        IEnumerable<QuestBranchDto> displayedQuests,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
        => QuestFailConditionDisplayBuilder.BuildFailRuleGroups(displayedQuests, questById, globalLocaleValue);

    internal static QuestBoardQuestDetailModel BuildQuestDetail(
        string paneKey,
        string questId,
        string title,
        string traderName,
        int? minLevel,
        bool isEventQuest,
        string? startDelay,
        IReadOnlyList<QuestReferenceDisplayModel> prerequisites,
        IReadOnlyList<QuestBoardFailRuleGroupModel> failRuleGroups,
        IReadOnlyList<QuestRewardDisplayModel> startingItems,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        string objectiveProgressSummary,
        IReadOnlyList<QuestRewardDisplayGroupModel> rewardGroups,
        IReadOnlyList<string> statusQuestIds,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false,
        bool isModded = false)
        => new(
            PaneKey: paneKey,
            QuestId: questId,
            Title: title,
            TraderName: traderName,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            StartDelay: startDelay,
            Prerequisites: prerequisites,
            FailRuleGroups: failRuleGroups,
            StartingItems: startingItems,
            Objectives: objectives,
            ObjectiveProgressSummary: objectiveProgressSummary,
            RewardGroups: rewardGroups,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember,
            IsModded: isModded);

    internal static QuestPaneSectionLabelsModel BuildSectionLabels(Func<string, string?> globalLocaleValue)
    {
        string Resolve(string? localeKey, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(localeKey))
            {
                var resolved = globalLocaleValue(localeKey!);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved!;
                }
            }

            return fallback;
        }

        return new QuestPaneSectionLabelsModel(
            Prerequisites: "Prerequisites",
            FailConditions: "Fail Conditions",
            InitialEquipment: Resolve("QuestInitialsEquipment", "Initial equipment"),
            Rewards: "Rewards",
            ProgressSummaryTemplate: "{0} / {1} complete");
    }

    internal static string BuildObjectiveProgressSummary(int completedCount, int totalCount, string template)
        => string.Format(CultureInfo.InvariantCulture, template, completedCount, totalCount);

    internal static bool ShouldShowObjectiveDividerAfter(int index, int totalCount, int interval = 5)
        => interval > 0 && index < totalCount - 1 && ((index + 1) % interval) == 0;

    internal static IReadOnlyList<QuestRewardDisplayModel> BuildRewardDisplayModels(
        IReadOnlyList<QuestRewardDto>? rewards,
        Func<string, bool> isSpecialItemTpl)
        => QuestRewardDisplayBuilder.BuildRewardDisplayModels(rewards, isSpecialItemTpl);

    internal static IReadOnlyList<QuestRewardDisplayGroupModel> BuildRewardDisplayGroups(
        IReadOnlyList<IReadOnlyList<QuestRewardDto>>? rewardSets,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyList<QuestRewardDisplayModel>? supplementalRewards = null,
        string? supplementalHeading = null)
        => QuestRewardDisplayBuilder.BuildRewardDisplayGroups(rewardSets, isSpecialItemTpl, supplementalRewards, supplementalHeading);

    internal static string NormalizeQuestTextKey(string? value)
        => QuestDisplayNameFormatter.NormalizeQuestTextKey(value);

    internal static string ResolveQuestDisplayName(
        string? questId,
        string? questTitleOrLocaleKey,
        Func<string, string?> globalLocaleValue,
        string fallback = "(Unknown quest)")
        => QuestDisplayNameFormatter.ResolveQuestDisplayName(questId, questTitleOrLocaleKey, globalLocaleValue, fallback);

    internal static bool CanCollapseBtrVariantFamily(QuestBranchDto quest)
        => QuestDisplayNameFormatter.CanCollapseBtrVariantFamily(quest);

    internal static string ResolveObjectiveMapName(MapRefDto? map)
        => QuestLocationLabelFormatter.ResolveObjectiveMapName(map);

    internal static string? TryExtractTraderRepAmount(string label)
        => QuestRewardDisplayBuilder.TryExtractTraderRepAmount(label);

    internal static string RemoveTraderRepAmount(string label)
        => QuestRewardDisplayBuilder.RemoveTraderRepAmount(label);

    internal static string TraderCssSlug(string? traderName)
        => QuestCssSlugFormatter.TraderCssSlug(traderName);

    internal static string Trunc(string value, int max)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= max)
        {
            return value;
        }

        return value[..(max - 3)] + "...";
    }

    internal static string JsString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length + 8);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': builder.Append("\\\\"); break;
                case '\'': builder.Append("\\'"); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                case '<': builder.Append("\\x3C"); break;
                case '>': builder.Append("\\x3E"); break;
                default:
                    if (ch < 32)
                    {
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    internal static string FormatRewardAmount(QuestRewardDto reward, QuestRewardPresentationKind kind)
        => QuestRewardDisplayBuilder.FormatRewardAmount(reward, kind);
}
