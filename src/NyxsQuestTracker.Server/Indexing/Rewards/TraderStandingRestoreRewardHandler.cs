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
        var restoreValue = QuestIndexJsonElementReader.TryGetDoubleIgnoreCase(reward, "value") ?? 0d;
        var valueText = QuestRewardHandlerContext.FormatNumericValue(restoreValue);
        var label = $"Restores {traderName} reputation to {valueText} if it is below {valueText} (not currently implemented by the SPT server)";
        return new[] { new QuestRewardDto("TraderStandingRestore", label, null) };
    }
}
