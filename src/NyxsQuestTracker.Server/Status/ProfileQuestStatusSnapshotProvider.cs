using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Status;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

/// <summary>
/// Builds quest status snapshots for selected profiles.
/// </summary>
[Injectable(InjectionType.Scoped)]
public sealed class ProfileQuestStatusSnapshotProvider
{
    private const string ApiVersion = "1";

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly QuestStatusVersionCache _statusVersionCache;

    /// <summary>
    /// Creates a profile quest status snapshot provider.
    /// </summary>
    public ProfileQuestStatusSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestStatusVersionCache statusVersionCache)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _statusVersionCache = statusVersionCache;
    }

    /// <summary>
    /// Builds a quest status snapshot for requested/selected profile.
    /// </summary>
    public QuestStatusResponseDto BuildStatusSnapshot(string? requestedProfileId = null)
    {
        var (profileId, nickname, side, level, pmcQuests, traderInfos, taskConditionCounters) = SelectProfileAndGetPmcQuests(requestedProfileId);

        var questStatusById = new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase);
        var completedByQuestId = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var quest in pmcQuests)
        {
            var questId = quest.QId.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            questStatusById[questId] = (QuestStatus)(int)quest.Status;

            var completed = (quest.CompletedConditions ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            completedByQuestId[questId] = completed;
        }

        var tree = _questIndexProvider.GetOrBuildTree(forceRebuild: false);
        var indexState = _questIndexProvider.GetIndexBuildStateSnapshot();
        var statusVersionInputs = _statusVersionCache.GetOrCreate(tree);
        var statusVersion = ComputeStatusVersion(statusVersionInputs, questStatusById, completedByQuestId, taskConditionCounters, indexState.CompletedUtc);

        return QuestStatusDeriver.Derive(
            tree: tree,
            apiVersion: ApiVersion,
            indexVersion: tree.IndexVersion,
            statusVersion: statusVersion,
            generatedAtUtc: DateTimeOffset.UtcNow,
            profileId: profileId,
            profileNickname: nickname,
            profileSide: side,
            profileLevel: level,
            traderInfos: traderInfos,
            questStatusById: questStatusById,
            completedConditionIdsByQuestId: completedByQuestId,
            taskConditionCounterByConditionId: taskConditionCounters);
    }

    private (string ProfileId, string Nickname, string Side, int Level, IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> PmcQuests, IReadOnlyList<QuestStatusTraderInfoDto> TraderInfos, IReadOnlyDictionary<string, int> TaskConditionCounters)
        SelectProfileAndGetPmcQuests(string? requestedProfileId)
    {
        var (profileId, pmc) = _profileResolver.Resolve(requestedProfileId);
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return (string.Empty, string.Empty, string.Empty, 0, Array.Empty<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>(), Array.Empty<QuestStatusTraderInfoDto>(), new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }

        var info = ProfileValueReader.GetObject(pmc, "Info");
        return (
            profileId,
            ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
            ProfileValueReader.GetString(info, "Side") ?? string.Empty,
            ProfileValueReader.GetInt(info, "Level"),
            ExtractPmcQuests(pmc),
            ExtractTraderInfos(pmc),
            ExtractTaskConditionCounters(pmc));
    }

    private static IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> ExtractPmcQuests(object? pmcData)
    {
        var quests = ProfileValueReader.GetObject(pmcData, "Quests");
        if (quests is IEnumerable<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> typedEnumerable)
        {
            return typedEnumerable.ToList();
        }

        if (quests is not IEnumerable enumerable)
        {
            return Array.Empty<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>();
        }

        var results = new List<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>();
        foreach (var quest in enumerable)
        {
            if (quest is SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus typedQuest)
            {
                results.Add(typedQuest);
            }
        }

        return results;
    }

    private static string ComputeStatusVersion(
        IReadOnlyList<PreparedQuestStatusVersionEntry> preparedEntries,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByQuestId,
        IReadOnlyDictionary<string, int> taskConditionCounters,
        string? indexCompletedUtc)
    {
        using var sha = SHA256.Create();

        void Add(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        Add("IDX|");
        Add(indexCompletedUtc ?? string.Empty);
        Add("|");

        foreach (var entry in preparedEntries)
        {
            var questId = entry.QuestId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            Add("Q|");
            Add(questId);
            Add("|");

            var status = questStatusById.TryGetValue(questId, out var resolvedStatus) ? resolvedStatus : QuestStatus.Locked;
            Add(((int)status).ToString(CultureInfo.InvariantCulture));
            Add("|");

            if (completedByQuestId.TryGetValue(questId, out var completed) && completed.Count > 0)
            {
                foreach (var conditionId in completed.Where(x => !string.IsNullOrWhiteSpace(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    Add(conditionId);
                    Add(",");
                }
            }

            foreach (var conditionId in entry.ConditionIds)
            {
                if (string.IsNullOrWhiteSpace(conditionId))
                {
                    continue;
                }

                if (taskConditionCounters.TryGetValue(conditionId, out var counter))
                {
                    Add("C|");
                    Add(conditionId);
                    Add("|");
                    Add(counter.ToString(CultureInfo.InvariantCulture));
                    Add(";");
                }
            }

            Add(";");
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    private static IReadOnlyDictionary<string, int> ExtractTaskConditionCounters(object? pmcData)
    {
        var counters = ProfileValueReader.GetObject(pmcData, "TaskConditionCounters");
        if (counters is null)
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        var results = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(counters))
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            var count = ExtractCounterValue(entry.Value);
            if (count < 0)
            {
                count = 0;
            }

            results[entry.Key.Trim()] = count;
        }

        return results;
    }

    private static int ExtractCounterValue(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        return value switch
        {
            int i => i,
            long l => (int)l,
            double d => (int)d,
            float f => (int)f,
            decimal m => (int)m,
            _ => ProfileValueReader.TryGetInt(value, "value", "Value", "count", "Count") ?? 0,
        };
    }

    private static IReadOnlyList<QuestStatusTraderInfoDto> ExtractTraderInfos(object? pmcData)
    {
        var tradersInfo = ProfileValueReader.GetObject(pmcData, "TradersInfo");
        var results = new List<QuestStatusTraderInfoDto>();

        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(tradersInfo))
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null)
            {
                continue;
            }

            results.Add(new QuestStatusTraderInfoDto(
                TraderId: entry.Key,
                LoyaltyLevel: ProfileValueReader.GetInt(entry.Value, "LoyaltyLevel"),
                SalesSum: ProfileValueReader.GetDouble(entry.Value, "SalesSum"),
                Standing: ProfileValueReader.GetDouble(entry.Value, "Standing"),
                NextResupply: ProfileValueReader.GetLong(entry.Value, "NextResupply"),
                Unlocked: ProfileValueReader.GetBool(entry.Value, "Unlocked"),
                Disabled: ProfileValueReader.GetBool(entry.Value, "Disabled")));
        }

        return results
            .OrderBy(x => x.TraderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
