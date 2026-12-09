using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class AssortmentUnlockRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "AssortmentUnlock", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var (itemTpl, itemName) = context.Helpers.TryResolveFirstRootItem(reward);
        var unlockTraderId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "traderId")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "targetTraderId")
            ?? context.DefaultTraderId;
        var traderNickname = context.Helpers.TryGetTraderNickname(unlockTraderId);
        var loyaltyLevel = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyalty")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

        string label;
        if (!string.IsNullOrWhiteSpace(itemName) && !string.IsNullOrWhiteSpace(traderNickname) && loyaltyLevel.HasValue)
        {
            label = context.Helpers.FormatPhrase("reward.assortment_unlock_full", itemName, traderNickname, loyaltyLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(itemName))
        {
            label = context.Helpers.FormatPhrase("reward.assortment_unlock_item", itemName);
        }
        else
        {
            label = context.Helpers.GetPhrase("reward.assortment_unlock_fallback");
        }

        return new[] { new QuestRewardDto("AssortmentUnlock", label, null, sourceItemTpl: itemTpl) };
    }
}
