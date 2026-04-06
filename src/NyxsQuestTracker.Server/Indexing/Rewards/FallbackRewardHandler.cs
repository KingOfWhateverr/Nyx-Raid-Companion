using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class FallbackRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => true;

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var type = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "type") ?? "Unknown";
        var label = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "id")
            ?? type;
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value");
        return new[] { new QuestRewardDto(type, label, amount) };
    }
}
