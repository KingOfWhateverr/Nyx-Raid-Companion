using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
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
        => quests
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestId))
            .GroupBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToDictionary(q => q.QuestId, q => q, StringComparer.OrdinalIgnoreCase);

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


    internal static IReadOnlyList<string> ResolveQuestLabels(
        IReadOnlyList<string>? questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
        => (questIds ?? Array.Empty<string>())
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .OrderBy(id => ResolveQuestDisplayName(id, questById[id].Title ?? questById[id].QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Select(id => ResolveQuestDisplayName(id, questById[id].Title ?? questById[id].QuestName, globalLocaleValue))
            .ToList();

    internal static IReadOnlyList<string> ResolvePrerequisiteLabels(
        QuestBranchDto quest,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        if (quest.StartRequirements is null || quest.StartRequirements.Count == 0)
        {
            return ResolveQuestLabels(quest.PrerequisiteQuestIds, questById, globalLocaleValue);
        }

        var labels = new List<string>();
        foreach (var requirement in quest.StartRequirements)
        {
            if (requirement is null || string.IsNullOrWhiteSpace(requirement.Kind))
            {
                continue;
            }

            if (requirement.Kind.Equals("Level", StringComparison.OrdinalIgnoreCase)
                && requirement.Value.HasValue)
            {
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add(compareMethod == ">="
                    ? $"Level {FormatRequirementNumber(requirement.Value.Value)}"
                    : $"Level {compareMethod} {FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("Quest", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(requirement.QuestId) || !questById.TryGetValue(requirement.QuestId, out var prerequisiteQuest))
                {
                    continue;
                }

                labels.Add(ResolveQuestDisplayName(
                    requirement.QuestId,
                    prerequisiteQuest.Title ?? prerequisiteQuest.QuestName,
                    globalLocaleValue));
                continue;
            }

            if (requirement.Kind.Equals("TraderLoyalty", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                labels.Add($"{traderName} LL{FormatRequirementNumber(requirement.Value.Value)}");
                continue;
            }

            if (requirement.Kind.Equals("TraderStanding", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(requirement.TraderId)
                && requirement.Value.HasValue)
            {
                var traderName = ResolveTraderDisplayName(requirement.TraderId, globalLocaleValue);
                var compareMethod = NormalizeCompareMethod(requirement.CompareMethod);
                labels.Add($"{traderName} rep {compareMethod} {requirement.Value.Value.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        return labels
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static IReadOnlyList<QuestRewardDisplayModel> BuildDependentUnlockRewards(
        string questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        IReadOnlyDictionary<string, List<string>> dependentsByQuestId,
        Func<string, string?> globalLocaleValue)
    {
        if (!dependentsByQuestId.TryGetValue(questId, out var dependentList))
        {
            return Array.Empty<QuestRewardDisplayModel>();
        }

        var sourceQuest = questById.TryGetValue(questId, out var resolvedSourceQuest)
            ? resolvedSourceQuest
            : null;
        var collapseBtrVariantFamilies = sourceQuest is not null
            && CanCollapseBtrVariantFamily(sourceQuest);

        var dependentQuests = dependentList
            .Where(id => !string.IsNullOrWhiteSpace(id) && questById.ContainsKey(id))
            .Select(id => questById[id]);

        var labels = collapseBtrVariantFamilies
            ? dependentQuests
                .GroupBy(GetDependentDisplayDedupKey, StringComparer.Ordinal)
                .OrderBy(g => ResolveQuestDisplayName(g.First().QuestId, g.First().Title ?? g.First().QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => ResolveQuestDisplayName(g.First().QuestId, g.First().Title ?? g.First().QuestName, globalLocaleValue))
                .ToList()
            : dependentQuests
                .OrderBy(q => ResolveQuestDisplayName(q.QuestId, q.Title ?? q.QuestName, globalLocaleValue), StringComparer.OrdinalIgnoreCase)
                .ThenBy(q => q.QuestId, StringComparer.OrdinalIgnoreCase)
                .Select(q => ResolveQuestDisplayName(q.QuestId, q.Title ?? q.QuestName, globalLocaleValue))
                .ToList();

        return labels
            .Select(label => new QuestRewardDisplayModel(
                QuestRewardPresentationKind.QuestUnlock,
                RewardBadgeText(QuestRewardPresentationKind.QuestUnlock),
                string.Empty,
                label))
            .ToList();
    }

    internal static IReadOnlyList<QuestBoardObjectiveInfoModel> BuildFailConditionInfo(
        IEnumerable<QuestConditionNodeDto> objectives,
        Func<string, string?> globalLocaleValue)
        => QuestBoardBtrVariantFamilySupport.GetDistinctFailConditions(objectives)
            .Select(objective => new QuestBoardObjectiveInfoModel(
                ResolveObjectiveMapName(objective.Map),
                objective.QuestType,
                ResolveFailConditionText(objective.ConditionText, globalLocaleValue)))
            .ToList();

    internal static QuestBoardQuestDetailModel BuildQuestDetail(
        string paneKey,
        string questId,
        string title,
        string traderName,
        int? minLevel,
        bool isEventQuest,
        string? startDelay,
        IReadOnlyList<string> prerequisiteLabels,
        IReadOnlyList<QuestBoardObjectiveInfoModel> failConditions,
        IReadOnlyList<QuestRewardDisplayModel> startingItems,
        IReadOnlyList<QuestBoardQuestObjectiveLineModel> objectives,
        string objectiveProgressSummary,
        IReadOnlyList<QuestRewardDisplayGroupModel> rewardGroups,
        IReadOnlyList<string> statusQuestIds,
        string? btrVariantFamilyKey = null,
        bool isBtrVariantFamilySummary = false,
        bool isBtrVariantFamilyMember = false)
        => new(
            PaneKey: paneKey,
            QuestId: questId,
            Title: title,
            TraderName: traderName,
            MinLevel: minLevel,
            IsEventQuest: isEventQuest,
            StartDelay: startDelay,
            PrerequisiteLabels: prerequisiteLabels,
            FailConditions: failConditions,
            StartingItems: startingItems,
            Objectives: objectives,
            ObjectiveProgressSummary: objectiveProgressSummary,
            RewardGroups: rewardGroups,
            StatusQuestIds: statusQuestIds,
            BtrVariantFamilyKey: btrVariantFamilyKey,
            IsBtrVariantFamilySummary: isBtrVariantFamilySummary,
            IsBtrVariantFamilyMember: isBtrVariantFamilyMember);

    private static string GetDependentDisplayDedupKey(QuestBranchDto dependentQuest)
        => CanCollapseBtrVariantFamily(dependentQuest)
           ? string.Concat("btr-family::", dependentQuest.QuestName)
           : dependentQuest.QuestId;

    private static string ResolveTraderDisplayName(string traderId, Func<string, string?> globalLocaleValue)
    {
        var normalizedTraderId = TraderIdentityRegistry.TryResolveTraderId(traderId) ?? traderId;
        var nickname = globalLocaleValue($"{normalizedTraderId} Nickname");
        if (!string.IsNullOrWhiteSpace(nickname))
        {
            if (nickname.Equals("caretaker", StringComparison.OrdinalIgnoreCase))
            {
                return "Lightkeeper";
            }

            if (nickname.Equals("arena", StringComparison.OrdinalIgnoreCase))
            {
                return "Ref";
            }

            if (nickname.Equals("БТР", StringComparison.OrdinalIgnoreCase) || nickname.Equals("BTR", StringComparison.OrdinalIgnoreCase))
            {
                return "BTR Driver";
            }

            return nickname;
        }

        return EnglishFallbacks.TryGetTraderNickname(normalizedTraderId, out var english)
            ? english
            : normalizedTraderId;
    }

    private static string NormalizeCompareMethod(string? compareMethod)
        => string.IsNullOrWhiteSpace(compareMethod) ? ">=" : compareMethod.Trim();

    private static string FormatRequirementNumber(double value)
    {
        var rounded = Math.Round(value);
        if (Math.Abs(value - rounded) < 0.000001d)
        {
            return rounded.ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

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
    {
        if (rewards is null || rewards.Count == 0)
        {
            return Array.Empty<QuestRewardDisplayModel>();
        }

        return rewards.Select(reward =>
        {
            var label = reward.Label ?? string.Empty;
            var kind = ClassifyRewardKind(reward, isSpecialItemTpl);
            var amount = FormatRewardAmount(reward, kind);
            if (kind is QuestRewardPresentationKind.TraderStandingPositive or QuestRewardPresentationKind.TraderStandingNegative)
            {
                amount = TryExtractTraderRepAmount(label) ?? string.Empty;
                label = RemoveTraderRepAmount(label);
            }

            return new QuestRewardDisplayModel(kind, RewardBadgeText(kind), amount, label);
        }).ToList();
    }

    internal static IReadOnlyList<QuestRewardDisplayGroupModel> BuildRewardDisplayGroups(
        IReadOnlyList<IReadOnlyList<QuestRewardDto>>? rewardSets,
        Func<string, bool> isSpecialItemTpl,
        IReadOnlyList<QuestRewardDisplayModel>? supplementalRewards = null,
        string? supplementalHeading = null)
    {
        var distinct = new List<IReadOnlyList<QuestRewardDisplayModel>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rewardSet in rewardSets ?? Array.Empty<IReadOnlyList<QuestRewardDto>>())
        {
            var rendered = BuildRewardDisplayModels(rewardSet, isSpecialItemTpl);
            var key = string.Join("", rendered.Select(RenderRewardKey));
            if (seen.Add(key))
            {
                distinct.Add(rendered);
            }
        }

        var supplemental = supplementalRewards is null
            ? Array.Empty<QuestRewardDisplayModel>()
            : DeduplicateRewardDisplays(supplementalRewards);

        if (distinct.Count <= 1)
        {
            var primaryRewards = distinct.Count == 1 ? distinct[0] : Array.Empty<QuestRewardDisplayModel>();
            return new[]
            {
                new QuestRewardDisplayGroupModel(
                    null,
                    AppendRewardDisplays(primaryRewards, supplemental))
            };
        }

        var groups = new List<QuestRewardDisplayGroupModel>(distinct.Count + (supplemental.Count > 0 ? 1 : 0));
        if (supplemental.Count > 0)
        {
            groups.Add(new QuestRewardDisplayGroupModel(supplementalHeading, supplemental));
        }

        for (var i = 0; i < distinct.Count; i++)
        {
            groups.Add(new QuestRewardDisplayGroupModel($"Route {i + 1}", distinct[i]));
        }

        return groups;
    }


    private static IReadOnlyList<QuestRewardDisplayModel> AppendRewardDisplays(
        IReadOnlyList<QuestRewardDisplayModel> primaryRewards,
        IReadOnlyList<QuestRewardDisplayModel> supplementalRewards)
    {
        if (supplementalRewards.Count == 0)
        {
            return primaryRewards;
        }

        var combined = new List<QuestRewardDisplayModel>(primaryRewards.Count + supplementalRewards.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reward in primaryRewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                combined.Add(reward);
            }
        }

        foreach (var reward in supplementalRewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                combined.Add(reward);
            }
        }

        return combined;
    }

    private static IReadOnlyList<QuestRewardDisplayModel> DeduplicateRewardDisplays(
        IReadOnlyList<QuestRewardDisplayModel> rewards)
    {
        if (rewards.Count <= 1)
        {
            return rewards;
        }

        var distinct = new List<QuestRewardDisplayModel>(rewards.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reward in rewards)
        {
            if (seen.Add(RenderRewardKey(reward)))
            {
                distinct.Add(reward);
            }
        }

        return distinct;
    }

    internal static string NormalizeQuestTextKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value!.Trim();
        return normalized.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .ToUpperInvariant();
    }

    internal static string ResolveQuestDisplayName(
        string? questId,
        string? questTitleOrLocaleKey,
        Func<string, string?> globalLocaleValue,
        string fallback = "(Unknown quest)")
    {
        var localizedById = TryResolveQuestNameFromLocale(questId, globalLocaleValue);
        if (!string.IsNullOrWhiteSpace(localizedById))
        {
            return localizedById!;
        }

        if (!string.IsNullOrWhiteSpace(questTitleOrLocaleKey))
        {
            var candidate = questTitleOrLocaleKey.Trim();
            var localizedCandidate = globalLocaleValue(candidate);
            if (!string.IsNullOrWhiteSpace(localizedCandidate))
            {
                return localizedCandidate!;
            }

            if (!LooksLikeQuestLocaleKey(candidate))
            {
                return candidate;
            }
        }

        return !string.IsNullOrWhiteSpace(questId) ? questId! : fallback;
    }

    internal static bool CanCollapseBtrVariantFamily(QuestBranchDto quest)
        => string.Equals(quest.TraderId, TraderIdentityRegistry.BtrDriver, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(quest.QuestName);

    private static string ResolveFailConditionText(string? conditionText, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(conditionText))
        {
            return "(No description)";
        }

        var trimmed = conditionText.Trim();
        const string questFailPrefix = "Do not complete the quest ";
        if (trimmed.StartsWith(questFailPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var targetQuestId = trimmed[questFailPrefix.Length..].Trim();
            var resolvedQuestName = ResolveQuestDisplayName(targetQuestId, targetQuestId, globalLocaleValue, targetQuestId);
            return string.Concat(questFailPrefix, resolvedQuestName);
        }

        if (LooksLikeQuestId(trimmed))
        {
            var resolvedQuestName = ResolveQuestDisplayName(trimmed, trimmed, globalLocaleValue, trimmed);
            return string.Concat(questFailPrefix, resolvedQuestName);
        }

        return trimmed;
    }

    private static string? TryResolveQuestNameFromLocale(string? questId, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return null;
        }

        foreach (var key in new[] { $"{questId} name", $"{questId} title" })
        {
            var localized = globalLocaleValue(key);
            if (!string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }
        }

        return null;
    }

    private static bool LooksLikeQuestId(string value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length >= 20
           && value.All(Uri.IsHexDigit);

    private static bool LooksLikeQuestLocaleKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !LooksLikeQuestId(parts[0]))
        {
            return false;
        }

        return parts[1].Equals("name", StringComparison.OrdinalIgnoreCase)
               || parts[1].Equals("title", StringComparison.OrdinalIgnoreCase);
    }

    private static string RenderRewardKey(QuestRewardDisplayModel reward)
        => string.Concat(
            reward.Kind.ToString(),
            "|", reward.BadgeText,
            "|", reward.Amount,
            "|", reward.Label);

    private static QuestRewardPresentationKind ClassifyRewardKind(QuestRewardDto reward, Func<string, bool> isSpecialItemTpl)
    {
        var type = reward.Type ?? string.Empty;
        if (LooksLikeCurrencyRoubles(reward))
        {
            return QuestRewardPresentationKind.CurrencyRoubles;
        }

        if (LooksLikeCurrencyDollars(reward))
        {
            return QuestRewardPresentationKind.CurrencyDollars;
        }

        if (LooksLikeCurrencyEuros(reward))
        {
            return QuestRewardPresentationKind.CurrencyEuros;
        }

        if (string.Equals(type, "Item", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(reward.SourceItemTpl) && isSpecialItemTpl(reward.SourceItemTpl!)
                ? QuestRewardPresentationKind.SpecialItem
                : QuestRewardPresentationKind.Item;
        }

        if (string.Equals(type, "Achievement", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Achievement;
        }

        if (string.Equals(type, "Experience", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.SkillExperience;
        }

        if (string.Equals(type, "Skill", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.SkillExperience;
        }

        if (string.Equals(type, "TraderStanding", StringComparison.OrdinalIgnoreCase))
        {
            var label = reward.Label ?? string.Empty;
            var amountText = TryExtractTraderRepAmount(label) ?? string.Empty;
            return amountText.StartsWith('-') ? QuestRewardPresentationKind.TraderStandingNegative : QuestRewardPresentationKind.TraderStandingPositive;
        }

        if (string.Equals(type, "TraderUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.TraderUnlock;
        }

        if (string.Equals(type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "ProductionScheme", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "TraderServiceUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Unlock;
        }

        return QuestRewardPresentationKind.Other;
    }

    private static bool LooksLikeCurrencyRoubles(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "5449016a4bdc2d6f028b456f", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Roubles", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    private static bool LooksLikeCurrencyDollars(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "5696686a4bdc2da3298b456a", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Dollars", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    private static bool LooksLikeCurrencyEuros(QuestRewardDto reward)
        => string.Equals(reward.Type, "Item", StringComparison.OrdinalIgnoreCase)
           && (string.Equals(reward.SourceItemTpl, "569668774bdc2da2298b4568", StringComparison.OrdinalIgnoreCase)
               || (reward.Label?.IndexOf("Euros", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

    internal static string RewardBadgeText(QuestRewardPresentationKind kind)
        => kind switch
        {
            QuestRewardPresentationKind.Item => "ITEM",
            QuestRewardPresentationKind.SpecialItem => "SPECIAL",
            QuestRewardPresentationKind.Achievement => "ACH",
            QuestRewardPresentationKind.CurrencyRoubles => "RUB",
            QuestRewardPresentationKind.CurrencyDollars => "USD",
            QuestRewardPresentationKind.CurrencyEuros => "EUR",
            QuestRewardPresentationKind.SkillExperience => "XP",
            QuestRewardPresentationKind.TraderStandingPositive => "REP+",
            QuestRewardPresentationKind.TraderStandingNegative => "REP-",
            QuestRewardPresentationKind.Unlock => "UNLOCK",
            QuestRewardPresentationKind.QuestUnlock => "QUESTS",
            QuestRewardPresentationKind.TraderUnlock => "TRADER",
            _ => "INFO"
        };

    internal static string ResolveObjectiveMapName(MapRefDto? map)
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

    internal static string? TryExtractTraderRepAmount(string label)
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

    internal static string RemoveTraderRepAmount(string label)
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

    internal static string TraderCssSlug(string? traderName)
    {
        if (string.IsNullOrWhiteSpace(traderName))
        {
            return "unknown";
        }

        var name = traderName.Trim();
        var builder = new StringBuilder(name.Length);
        var lastDash = false;

        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
                lastDash = false;
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                builder.Append((char)(ch + 32));
                lastDash = false;
                continue;
            }

            if (ch == ' ' || ch == '_' || ch == '-')
            {
                if (!lastDash && builder.Length > 0)
                {
                    builder.Append('-');
                    lastDash = true;
                }
            }
        }

        var slug = builder.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "unknown" : slug;
    }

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
    {
        if (reward.Amount is null)
        {
            return string.Empty;
        }

        var formattedNumber = reward.Amount.Value.ToString("N0", CultureInfo.InvariantCulture);
        return kind switch
        {
            QuestRewardPresentationKind.CurrencyRoubles => $"₽{formattedNumber} RUB",
            QuestRewardPresentationKind.CurrencyDollars => $"${formattedNumber} USD",
            QuestRewardPresentationKind.CurrencyEuros => $"€{formattedNumber} EUR",
            _ => formattedNumber
        };
    }
}
