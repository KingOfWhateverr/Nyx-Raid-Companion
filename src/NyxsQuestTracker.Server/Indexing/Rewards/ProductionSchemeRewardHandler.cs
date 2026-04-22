using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class ProductionSchemeRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "ProductionScheme", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var productName = context.Helpers.TryResolveFirstRootItemName(reward);
        var areaType = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "traderId")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "areaType")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "targetAreaType");
        var areaName = context.Helpers.TryGetHideoutAreaName(areaType);
        var areaLevel = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "loyaltyLevel")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "requiredLevel")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "level");

        string label;
        if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName) && areaLevel.HasValue)
        {
            label = $"Unlock craft for {productName} at {areaName} level {areaLevel.Value}";
        }
        else if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
        {
            label = $"Unlock craft for {productName} at {areaName}";
        }
        else if (!string.IsNullOrWhiteSpace(productName))
        {
            label = $"Unlock craft for {productName}";
        }
        else
        {
            label = "Craft unlock";
        }

        return new[] { new QuestRewardDto("ProductionScheme", label, null) };
    }
}
