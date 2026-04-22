using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class TraderStandingRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "TraderStanding", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var targetTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target") ?? context.DefaultTraderId;
        var traderNickname = context.Helpers.TryGetTraderNickname(targetTraderId);
        var value = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value");
        var label = traderNickname is null ? "Trader Rep" : $"{traderNickname} Rep";
        if (value.HasValue)
        {
            label = $"{label} {QuestRewardHandlerContext.FormatTraderStandingValue(value.Value)}";
        }

        return new[] { new QuestRewardDto("TraderStanding", label, null) };
    }
}
