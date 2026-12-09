using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class AchievementRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Achievement", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var achievementId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? string.Empty;
        var achievementName = string.IsNullOrWhiteSpace(achievementId)
            ? null
            : context.Helpers.AchievementNameOrId(achievementId);
        var label = string.IsNullOrWhiteSpace(achievementName)
            ? context.Helpers.GetPhrase("reward.achievement_fallback")
            : context.Helpers.FormatPhrase("reward.achievement_named", achievementName);
        return new[] { new QuestRewardDto("Achievement", label, null) };
    }
}
