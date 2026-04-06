using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class ItemRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Item", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        if (!QuestIndexJsonElementReader.TryGetPropertyIgnoreCase(reward, "items", out var itemsArr) || itemsArr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<QuestRewardDto>();
        }

        return context.Helpers.AggregateItemRewards(itemsArr);
    }
}
