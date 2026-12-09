using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class ExperienceRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Experience", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        return new[] { new QuestRewardDto("Experience", context.Helpers.GetPhrase("reward.experience"), amount) };
    }
}
