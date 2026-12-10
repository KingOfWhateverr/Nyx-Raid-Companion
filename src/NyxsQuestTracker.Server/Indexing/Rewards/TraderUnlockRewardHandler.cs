using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class TraderUnlockRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "TraderUnlock", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? context.DefaultTraderId;
        var traderName = context.Helpers.ResolveTraderUnlockName(unlockTraderId);
        var label = string.IsNullOrWhiteSpace(traderName)
            ? context.Helpers.GetPhrase("reward.trader_unlock_fallback")
            : context.Helpers.FormatPhrase("reward.trader_unlock_named", traderName);
        var normalizedTraderId = string.IsNullOrWhiteSpace(unlockTraderId) ? null : unlockTraderId.Trim();
        return new[] { new QuestRewardDto("TraderUnlock", label, null, targetTraderId: normalizedTraderId) };
    }
}
