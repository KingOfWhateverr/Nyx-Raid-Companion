using System;
using System.Collections.Generic;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing.Rewards;

internal sealed class SkillRewardHandler : IQuestRewardHandler
{
    public bool CanHandle(string rewardType)
        => string.Equals(rewardType, "Skill", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<QuestRewardDto> Handle(JsonElement reward, QuestRewardExtractionContext context)
    {
        var skillId = QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "target")
            ?? QuestIndexJsonElementReader.TryGetStringIgnoreCase(reward, "skillName");
        var skillName = context.Helpers.ResolveSkillName(skillId);
        var amount = QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "value")
            ?? QuestIndexJsonElementReader.TryGetIntIgnoreCase(reward, "Value");
        var label = string.IsNullOrWhiteSpace(skillName)
            ? context.Helpers.GetPhrase("reward.skill_exp_fallback")
            : context.Helpers.FormatPhrase("reward.skill_exp_named", skillName);
        return new[] { new QuestRewardDto("Skill", label, amount) };
    }
}
