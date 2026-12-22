using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Util;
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
        Dictionary<string, IReadOnlySet<string>>? whitelist = null;
        if (_taskConfig.ProfileWhitelist is { Count: > 0 } rawWhitelist)
        {
            whitelist = new Dictionary<string, IReadOnlySet<string>>(rawWhitelist.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in rawWhitelist)
            {
                var normalizedEditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var edition in entry.Value ?? [])
                {
                    var normalized = EditionTokenNormalizer.Normalize(edition);
                    if (normalized.Length > 0)
                    {
                        normalizedEditions.Add(normalized);
                    }
                }

                whitelist[entry.Key.ToString()] = normalizedEditions;
            }
        }

        Dictionary<string, IReadOnlySet<string>>? blacklist = null;
        if (_taskConfig.ProfileBlacklist is { Count: > 0 } rawBlacklist)
        {
            var mutableBlacklist = new Dictionary<string, HashSet<string>>(rawBlacklist.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in rawBlacklist)
            {
                var normalizedEdition = EditionTokenNormalizer.Normalize(entry.Key);
                if (normalizedEdition.Length == 0)
                {
                    continue;
                }

                if (!mutableBlacklist.TryGetValue(normalizedEdition, out var blockedTaskIds))
                {
                    blockedTaskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    mutableBlacklist[normalizedEdition] = blockedTaskIds;
                }

                blockedTaskIds.UnionWith(ToTaskIdSet(entry.Value));
            }

            blacklist = mutableBlacklist.ToDictionary(
                static entry => entry.Key,
                static entry => (IReadOnlySet<string>)entry.Value,
                StringComparer.OrdinalIgnoreCase);
        }

        return new TaskConfigSnapshot(
            ToTaskIdSet(_taskConfig.UsecOnlyQuests),
            ToTaskIdSet(_taskConfig.BearOnlyQuests),
            _taskConfig.ShowNonSeasonalEventQuests,
            whitelist,
            blacklist)
        {
            WithheldTaskIds = ToTaskIdSet(_taskConfig.WithheldQuests),
            RetiredTaskIds = ToTaskIdSet(_taskConfig.RetiredQuests),
            HiddenVariableGates = (_taskConfig.HiddenVariableGates ?? []).ToDictionary(
                pair => pair.Key.ToString(), pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            SharedAssortUnlocks = (_taskConfig.SharedAssortUnlocks ?? []).ToDictionary(
                pair => pair.Key.ToString(), pair => (IReadOnlySet<string>)ToTaskIdSet(pair.Value), StringComparer.OrdinalIgnoreCase),
            QuestLocationUnlocks = (_taskConfig.QuestLocationUnlocks ?? []).ToDictionary(
                pair => pair.Key.ToString(), pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            FixedRepeatableQuests = _taskConfig.FixedRepeatableQuests?.ToArray() ?? [],
        };
    }

    public bool ShowNonSeasonalEventTasks => _taskConfig.ShowNonSeasonalEventQuests;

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
        public IReadOnlySet<string> WithheldTaskIds { get; init; } = new HashSet<string>();
        public IReadOnlySet<string> RetiredTaskIds { get; init; } = new HashSet<string>();
        public IReadOnlyDictionary<string, HiddenVariableGate> HiddenVariableGates { get; init; } = new Dictionary<string, HiddenVariableGate>();
        public IReadOnlyDictionary<string, IReadOnlySet<string>> SharedAssortUnlocks { get; init; } = new Dictionary<string, IReadOnlySet<string>>();
        public IReadOnlyDictionary<string, string> QuestLocationUnlocks { get; init; } = new Dictionary<string, string>();
        public IReadOnlyList<FixedRepeatableQuestConfig> FixedRepeatableQuests { get; init; } = [];

        public static TaskConfigSnapshot Empty => new(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            ShowNonSeasonalEventTasks: false);

        public bool AllowsEdition(string taskId, string? edition)
        {
            var normalized = EditionTokenNormalizer.Normalize(edition);
            if (normalized.Length == 0)
            {
                return true;
            }

            if (ProfileBlacklist is { } blacklist)
            {
                if (blacklist.TryGetValue(normalized, out var blocked) && blocked.Contains(taskId))
                {
                    return false;
                }

                foreach (var entry in blacklist)
                {
                    if (string.Equals(EditionTokenNormalizer.Normalize(entry.Key), normalized, StringComparison.OrdinalIgnoreCase)
                        && entry.Value.Contains(taskId))
                    {
                        return false;
                    }
                }
            }

            if (ProfileWhitelist is { } whitelist && whitelist.TryGetValue(taskId, out var allowed))
            {
                if (allowed.Contains(normalized))
                {
                    return true;
                }

                foreach (var candidate in allowed)
                {
                    if (string.Equals(EditionTokenNormalizer.Normalize(candidate), normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                return false;
            }

            return true;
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
