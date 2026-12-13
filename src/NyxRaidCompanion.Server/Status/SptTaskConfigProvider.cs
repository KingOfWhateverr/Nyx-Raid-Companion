using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Server.Indexing;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class SptTaskConfigProvider
{
    private readonly QuestConfig _taskConfig;

    public SptTaskConfigProvider(QuestConfig taskConfig)
    {
        _taskConfig = taskConfig;
    }

    public TaskConfigSnapshot GetOrLoad()
    {
        // Project a fresh snapshot so changes made by other server mods remain visible.
        return new TaskConfigSnapshot(
            ToTaskIdSet(_taskConfig.UsecOnlyQuests),
            ToTaskIdSet(_taskConfig.BearOnlyQuests),
            _taskConfig.ShowNonSeasonalEventQuests,
            _taskConfig.ProfileWhitelist?.ToDictionary(
                static entry => entry.Key.ToString(),
                static entry => (IReadOnlySet<string>)new HashSet<string>(entry.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase),
            _taskConfig.ProfileBlacklist?.ToDictionary(
                static entry => entry.Key,
                static entry => (IReadOnlySet<string>)ToTaskIdSet(entry.Value),
                StringComparer.OrdinalIgnoreCase));
    }

    internal IReadOnlyList<EventTaskGateDefinition> ReadEventTaskGates()
        => ProjectEventTaskGates(_taskConfig.EventQuests);

    internal static IReadOnlyList<EventTaskGateDefinition> ProjectEventTaskGates(
        IEnumerable<KeyValuePair<MongoId, EventQuestData>>? eventTasks)
    {
        var categoriesById = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (taskId, eventData) in eventTasks ?? Array.Empty<KeyValuePair<MongoId, EventQuestData>>())
        {
            var id = taskId.ToString().Trim();
            if (id.Length == 0 || eventData is null)
            {
                continue;
            }

            if (!categoriesById.TryGetValue(id, out var categories))
            {
                categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                categoriesById[id] = categories;
            }

            categories.Add(ToCategoryToken(eventData.Season));
        }

        return categoriesById
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new EventTaskGateDefinition(
                pair.Key,
                pair.Value.OrderBy(category => category, StringComparer.Ordinal).ToArray()))
            .ToArray();
    }

    private static string ToCategoryToken(SeasonalEventType season)
    {
        return season switch
        {
            SeasonalEventType.Christmas => EventTaskCategoryTokens.Christmas,
            SeasonalEventType.Halloween => EventTaskCategoryTokens.Halloween,
            _ => EventTaskCategoryTokens.General
        };
    }

    private static HashSet<string> ToTaskIdSet(IEnumerable<MongoId>? taskIds)
        => new(
            (taskIds ?? Array.Empty<MongoId>())
                .Select(taskId => taskId.ToString())
                .Where(taskId => !string.IsNullOrWhiteSpace(taskId)),
            StringComparer.OrdinalIgnoreCase);

    public sealed record TaskConfigSnapshot(
        IReadOnlySet<string> UsecOnlyTaskIds,
        IReadOnlySet<string> BearOnlyTaskIds,
        bool ShowNonSeasonalEventTasks = false,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? ProfileWhitelist = null,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? ProfileBlacklist = null)
    {
        public static TaskConfigSnapshot Empty => new(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ShowNonSeasonalEventTasks: false);

        public bool AllowsEdition(string taskId, string? edition)
        {
            if (string.IsNullOrWhiteSpace(edition))
            {
                return true;
            }

            var normalized = edition.Trim();
            if (ProfileBlacklist is { } blacklist && blacklist.TryGetValue(normalized, out var blocked) && blocked.Contains(taskId))
            {
                return false;
            }

            return ProfileWhitelist is not { } whitelist
                || !whitelist.TryGetValue(taskId, out var allowed)
                || allowed.Contains(normalized);
        }

        public string? TryGetRequiredSideOverride(string taskId)
        {
            if (string.IsNullOrWhiteSpace(taskId))
            {
                return null;
            }

            var id = taskId.Trim();
            if (UsecOnlyTaskIds.Contains(id)) return "usec";
            if (BearOnlyTaskIds.Contains(id)) return "bear";
            return null;
        }
    }
}
