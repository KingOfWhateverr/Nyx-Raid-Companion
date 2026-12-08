using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class PocketsRewardHandler : IQuestRewardHandler
{
    private const string DefaultLabel = "Expanded Pockets";

    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Pockets", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var target = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id");
        var label = ResolveLabel(target, context.Helpers.ItemNameOrTpl);

        return new[] { new QuestRewardDto("Pockets", label, null) };
    }

    internal static string ResolveLabel(string? target, Func<string, string?> resolveItemName)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return DefaultLabel;
        }

        var trimmed = target.Trim();
        var resolved = resolveItemName(trimmed);
        return string.IsNullOrWhiteSpace(resolved)
            || string.Equals(resolved.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(resolved.Trim(), "Pockets", StringComparison.OrdinalIgnoreCase)
            ? DefaultLabel
            : resolved.Trim();
    }
}
