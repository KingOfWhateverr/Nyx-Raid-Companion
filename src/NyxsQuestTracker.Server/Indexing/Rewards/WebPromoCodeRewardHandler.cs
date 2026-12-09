using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class WebPromoCodeRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "WebPromoCode", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        string? promoSummary = null;
        for (var i = 0; i < context.NotificationPopupSummaries.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(context.NotificationPopupSummaries[i]))
            {
                promoSummary = context.NotificationPopupSummaries[i];
                break;
            }
        }

        var label = string.IsNullOrWhiteSpace(promoSummary)
            ? context.Helpers.GetPhrase("reward.web_promo_fallback")
            : context.Helpers.FormatPhrase("reward.web_promo_named", promoSummary);
        return new[] { new QuestRewardDto("WebPromoCode", label, null) };
    }
}
