using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestRewardDisplayBuilder
{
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
            && QuestDisplayNameFormatter.CanCollapseBtrVariantFamily(sourceQuest);

        var dependentQuests = new List<QuestBranchDto>(dependentList.Count);
        foreach (var dependentQuestId in dependentList)
        {
            if (string.IsNullOrWhiteSpace(dependentQuestId) || !questById.TryGetValue(dependentQuestId, out var dependentQuest))
            {
                continue;
            }

            dependentQuests.Add(dependentQuest);
        }

        var dependentLabelByQuestId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string ResolveDependentLabel(QuestBranchDto quest)
        {
            if (dependentLabelByQuestId.TryGetValue(quest.QuestId, out var label))
            {
                return label;
            }

            label = QuestDisplayNameFormatter.ResolveQuestDisplayName(quest.QuestId, quest.Title ?? quest.QuestName, globalLocaleValue);
            dependentLabelByQuestId[quest.QuestId] = label;
            return label;
        }

        var references = collapseBtrVariantFamilies
            ? dependentQuests
                .GroupBy(GetDependentDisplayDedupKey, StringComparer.Ordinal)
                .Select(group => (Key: group.Key, QuestId: group.First().QuestId, Label: ResolveDependentLabel(group.First())))
                .OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : dependentQuests
                .Select(quest => (Key: quest.QuestId, QuestId: quest.QuestId, Label: ResolveDependentLabel(quest)))
                .OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList();

        return references
            .Select(reference => new QuestRewardDisplayModel(
                QuestRewardPresentationKind.QuestUnlock,
                QuestBadgeBuilder.RewardBadgeText(QuestRewardPresentationKind.QuestUnlock),
                string.Empty,
                reference.Label,
                reference.QuestId))
            .ToList();
    }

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
            var amount = FormatRewardAmountCore(reward, kind);
            if (kind is QuestRewardPresentationKind.TraderStandingPositive or QuestRewardPresentationKind.TraderStandingNegative)
            {
                amount = TryExtractTraderRepAmount(label) ?? string.Empty;
                label = RemoveTraderRepAmount(label);
            }

            return new QuestRewardDisplayModel(kind, QuestBadgeBuilder.RewardBadgeText(kind), amount, label);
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
            var key = string.Join("\u001f", rendered.Select(RenderRewardKey));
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

    internal static string FormatRewardAmount(QuestRewardDto reward, QuestRewardPresentationKind kind)
        => FormatRewardAmountCore(reward, kind);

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

    private static string GetDependentDisplayDedupKey(QuestBranchDto dependentQuest)
        => QuestDisplayNameFormatter.CanCollapseBtrVariantFamily(dependentQuest)
           ? string.Concat("btr-family::", dependentQuest.QuestName)
           : dependentQuest.QuestId;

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
            return QuestRewardPresentationKind.Experience;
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

        if (string.Equals(type, "TraderServiceUnlock", StringComparison.OrdinalIgnoreCase))
        {
            return QuestRewardPresentationKind.Service;
        }

        if (string.Equals(type, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "ProductionScheme", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase))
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

    private static string FormatRewardAmountCore(QuestRewardDto reward, QuestRewardPresentationKind kind)
    {
        if (reward.Amount is null)
        {
            return string.Empty;
        }

        var formattedNumber = reward.Amount.Value.ToString("N0", CultureInfo.InvariantCulture);
        return kind switch
        {
            QuestRewardPresentationKind.CurrencyRoubles => $"₽{formattedNumber}",
            QuestRewardPresentationKind.CurrencyDollars => $"${formattedNumber}",
            QuestRewardPresentationKind.CurrencyEuros => $"€{formattedNumber}",
            _ => formattedNumber
        };
    }
}
