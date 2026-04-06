using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class CustomizationRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "CustomizationDirect", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rewardType, "CustomizationUnlock", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rewardType, "Customization", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var customizationId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "customizationId")
            ?? string.Empty;

        string label;
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            label = "Hideout Customization";
        }
        else
        {
            var resolvedCustomizationName = context.Helpers.CustomizationNameOrId(customizationId);
            label = string.IsNullOrWhiteSpace(resolvedCustomizationName)
                ? "Hideout Customization"
                : $"Hideout Customization: {resolvedCustomizationName}";
        }

        return new[] { new QuestRewardDto("CustomizationDirect", label, null) };
    }
}
