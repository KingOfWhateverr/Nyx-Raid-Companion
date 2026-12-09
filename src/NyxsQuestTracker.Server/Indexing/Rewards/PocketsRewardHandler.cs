using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class PocketsRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Pockets", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var target = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id");
        var label = ResolveLabel(target, context.Helpers.ItemNameOrTpl, context.Helpers.ActiveLocaleCode);

        return new[] { new QuestRewardDto("Pockets", label, null) };
    }

    internal static string ResolveLabel(string? target, Func<string, string?> resolveItemName, string? localeCode = null)
    {
        var fallback = ServerPhraseCatalog.Get(localeCode, "reward.pockets_fallback");
        if (string.IsNullOrWhiteSpace(target))
        {
            return fallback;
        }

        var trimmed = target.Trim();
        var resolved = resolveItemName(trimmed);
        return string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(resolved.Trim(), "Pockets", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : resolved.Trim();
    }
}
