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
        var (productTpl, productName) = context.Helpers.TryResolveFirstRootItem(reward);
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
            label = context.Helpers.FormatPhrase("reward.production_unlock_full", productName, areaName, areaLevel.Value);
        }
        else if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
        {
            label = context.Helpers.FormatPhrase("reward.production_unlock_area", productName, areaName);
        }
        else if (!string.IsNullOrWhiteSpace(productName))
        {
            label = context.Helpers.FormatPhrase("reward.production_unlock_item", productName);
        }
        else
        {
            label = context.Helpers.GetPhrase("reward.production_unlock_fallback");
        }

        return new[] { new QuestRewardDto("ProductionScheme", label, null, sourceItemTpl: productTpl) };
    }
}
