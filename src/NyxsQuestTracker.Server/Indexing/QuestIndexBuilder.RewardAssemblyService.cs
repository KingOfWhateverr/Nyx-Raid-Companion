using System;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestRewardAssemblyService
{
    private readonly QuestIndexBuilder _owner;

    public QuestRewardAssemblyService(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestRewardBuildModel Assemble(QuestDefinitionBuildModel definition)
    {
        JsonElement questJson;
        try
        {
            questJson = _owner._rewardExtractor.SerializeQuest(definition.Quest, _owner.SerializeToJsonElement);
        }
        catch
        {
            questJson = default;
        }

        var rewards = questJson.ValueKind == JsonValueKind.Object
            ? _owner._rewardExtractor.ExtractQuestSuccessRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();
        var derivedAssortRewards = _owner._questAssortUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedServiceRewards = _owner._questServiceUnlockIndex.GetRewardsForQuest(definition.QuestId);
        var derivedProductionRewards = _owner._questProductionUnlockIndex.GetRewardsForQuest(definition.QuestId);
        rewards = _owner._rewardExtractor.MergeRewards(rewards, derivedAssortRewards, derivedServiceRewards, derivedProductionRewards);

        var startingItems = questJson.ValueKind == JsonValueKind.Object
            ? _owner._rewardExtractor.ExtractQuestStartedItemRewards(questJson)
            : Array.Empty<QuestRewardDto>();

        var failRewards = questJson.ValueKind == JsonValueKind.Object
            ? _owner._rewardExtractor.ExtractQuestFailRewards(questJson, definition.TraderId)
            : Array.Empty<QuestRewardDto>();

        return new QuestRewardBuildModel(startingItems, rewards, failRewards);
    }
}
