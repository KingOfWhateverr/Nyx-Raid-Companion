using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class TraderStandingRestoreRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "TraderStandingRestore", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? context.DefaultTraderId
            ?? string.Empty;
        var traderName = context.Helpers.ResolveTraderDisplayName(targetTraderId);
        var rawValue = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var restoreValue = rawValue ?? 0d;
        var valueText = QuestRewardHandlerContext.FormatNumericValue(restoreValue);
        var label = context.Helpers.FormatPhrase("reward.trader_standing_restore", traderName, valueText);
        return new[]
        {
            new QuestRewardDto(
                "TraderStandingRestore",
                label,
                null,
                targetTraderId: string.IsNullOrWhiteSpace(targetTraderId) ? null : targetTraderId.Trim(),
                standingDelta: rawValue)
        };
    }
}
