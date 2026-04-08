using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestDisplayNameFormatter
{
    internal static IReadOnlyList<string> ResolveQuestLabels(
        IReadOnlyList<string>? questIds,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        var resolved = new List<(string QuestId, string Label)>();
        foreach (var questId in questIds ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(questId) || !questById.TryGetValue(questId, out var quest))
            {
                continue;
            }

            resolved.Add((
                questId,
                ResolveQuestDisplayName(questId, quest.Title ?? quest.QuestName, globalLocaleValue)));
        }

        return resolved
            .OrderBy(entry => entry.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.QuestId, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Label)
            .ToList();
    }

    internal static string NormalizeQuestTextKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value.Trim();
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

    internal static string ResolveTraderDisplayName(string traderId, Func<string, string?> globalLocaleValue)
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

    internal static string ResolveRelatedQuestName(
        string? questId,
        IReadOnlyDictionary<string, QuestBranchDto> questById,
        Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return string.Empty;
        }

        if (questById.TryGetValue(questId, out var quest))
        {
            return ResolveQuestDisplayName(quest.QuestId, quest.Title ?? quest.QuestName, globalLocaleValue);
        }

        var localized = TryResolveQuestNameFromLocale(questId, globalLocaleValue);
        return !string.IsNullOrWhiteSpace(localized) ? localized! : questId;
    }

    internal static string ResolveFailConditionText(string? conditionText, Func<string, string?> globalLocaleValue)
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

    internal static bool CanCollapseBtrVariantFamily(QuestBranchDto quest)
        => string.Equals(quest.TraderId, TraderIdentityRegistry.BtrDriver, StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(quest.QuestName);

    private static string? TryResolveQuestNameFromLocale(string? questId, Func<string, string?> globalLocaleValue)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return null;
        }

        var localized = globalLocaleValue($"{questId} name");
        if (!string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        localized = globalLocaleValue($"{questId} title");
        if (!string.IsNullOrWhiteSpace(localized))
        {
            return localized;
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
}
