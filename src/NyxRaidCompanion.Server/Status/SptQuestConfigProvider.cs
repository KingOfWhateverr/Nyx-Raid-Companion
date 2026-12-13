using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class SptQuestConfigProvider
{
    private readonly QuestConfig _questConfig;

    public SptQuestConfigProvider(QuestConfig questConfig)
    {
        _questConfig = questConfig;
    }

    public QuestConfigSnapshot GetOrLoad()
    {
        // Project a fresh snapshot so changes made by other server mods remain visible.
        return new QuestConfigSnapshot(
            ToQuestIdSet(_questConfig.UsecOnlyQuests),
            ToQuestIdSet(_questConfig.BearOnlyQuests),
            _questConfig.ShowNonSeasonalEventQuests);
    }

    private static HashSet<string> ToQuestIdSet(IEnumerable<MongoId>? questIds)
        => new(
            (questIds ?? Array.Empty<MongoId>())
                .Select(questId => questId.ToString())
                .Where(questId => !string.IsNullOrWhiteSpace(questId)),
            StringComparer.OrdinalIgnoreCase);

    public sealed record QuestConfigSnapshot(
        IReadOnlySet<string> UsecOnlyQuestIds,
        IReadOnlySet<string> BearOnlyQuestIds,
        bool ShowNonSeasonalEventQuests = false)
    {
        public static QuestConfigSnapshot Empty => new(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ShowNonSeasonalEventQuests: false);

        public string? TryGetRequiredSideOverride(string questId)
        {
            if (string.IsNullOrWhiteSpace(questId))
            {
                return null;
            }

            var id = questId.Trim();
            if (UsecOnlyQuestIds.Contains(id)) return "usec";
            if (BearOnlyQuestIds.Contains(id)) return "bear";
            return null;
        }
    }
}
