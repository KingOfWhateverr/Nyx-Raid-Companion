using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal interface IQuestRewardHandler
{
    bool CanHandle(string rewardType);

    IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context);
}
