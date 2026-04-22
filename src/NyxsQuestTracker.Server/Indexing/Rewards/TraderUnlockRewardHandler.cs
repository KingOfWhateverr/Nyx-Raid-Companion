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
            ? "Unlocks trader"
            : $"Unlocks {traderName} as trader";
        return new[] { new QuestRewardDto("TraderUnlock", label, null) };
    }
}
