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

[Injectable(InjectionType.Scoped)]
public sealed class ProfileQuestStatusSnapshotProvider
{
    private const string ApiVersion = "1";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly QuestStatusVersionCache _statusVersionCache;
    private readonly QuestBoardSnapshotCache _snapshotCache;

    public ProfileQuestStatusSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestStatusVersionCache statusVersionCache,
        QuestBoardSnapshotCache snapshotCache)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _statusVersionCache = statusVersionCache;
        _snapshotCache = snapshotCache;
    }

    public QuestStatusVersionResponseDto BuildStatusVersion(string? requestedProfileId = null)
    {
        return BuildStatusVersion(PrepareStatusSnapshot(requestedProfileId));
    }

    internal PreparedStatusSnapshot PrepareStatusSnapshot(string? requestedProfileId = null)
    {
        var (profileId, pmc) = _profileResolver.Resolve(requestedProfileId);
        return _snapshotCache.GetOrCreate(
            "status",
            profileId,
            SnapshotCacheLifetime,
            () => PrepareStatusSnapshotCore(profileId, pmc));
    }

    private PreparedStatusSnapshot PrepareStatusSnapshotCore(string profileId, object? pmc)
    {
        var progress = BuildProfileProgress(profileId, pmc);
        var tree = _questIndexProvider.GetOrBuildTree(forceRebuild: false);
        var versionKeys = _statusVersionCache.GetOrCreateVersionKeys(tree);
        var statusVersion = ComputeStatusVersion(
            versionKeys,
            progress.ProfileId,
            progress.Nickname,
            progress.Side,
            progress.Level,
            progress.TraderInfos,
            progress.QuestStatusById,
            progress.CompletedByQuestId,
            progress.TaskConditionCounters,
            tree.IndexVersion);

        var version = new QuestStatusVersionResponseDto(
            ApiVersion: ApiVersion,
            IndexVersion: tree.IndexVersion,
            StatusVersion: statusVersion,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: BuildProfileDto(progress));

        return new PreparedStatusSnapshot(progress, tree, version);
    }

    internal static QuestStatusVersionResponseDto BuildStatusVersion(PreparedStatusSnapshot prepared)
        => prepared.Version;

    public QuestStatusUnchangedResponseDto BuildUnchangedStatus(QuestStatusVersionResponseDto version)
        => new(
            ApiVersion: version.ApiVersion,
            IndexVersion: version.IndexVersion,
            StatusVersion: version.StatusVersion,
            GeneratedAtUtc: version.GeneratedAtUtc,
            Unchanged: true,
            Profile: version.Profile);

    public QuestStatusResponseDto BuildStatusSnapshot(string? requestedProfileId = null)
    {
        return BuildStatusSnapshot(PrepareStatusSnapshot(requestedProfileId));
    }

    internal QuestStatusResponseDto BuildStatusSnapshot(PreparedStatusSnapshot prepared)
    {
        var progress = prepared.Progress;
        var projection = _statusVersionCache.GetOrCreateProjection(prepared.Tree);

        return QuestStatusDeriver.Derive(
            projection: projection,
            apiVersion: ApiVersion,
            statusVersion: prepared.Version.StatusVersion,
            generatedAtUtc: DateTimeOffset.UtcNow,
            profileId: progress.ProfileId,
            profileNickname: progress.Nickname,
            profileSide: progress.Side,
            profileLevel: progress.Level,
            traderInfos: progress.TraderInfos,
            questStatusById: progress.QuestStatusById,
            completedConditionIdsByQuestId: progress.CompletedByQuestId,
            taskConditionCounterByConditionId: progress.TaskConditionCounters);
    }

    private static ProfileQuestProgress BuildProfileProgress(string profileId, object? pmc)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return new ProfileQuestProgress(
                string.Empty,
                string.Empty,
                string.Empty,
                0,
                new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<QuestStatusTraderInfoDto>(),
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }

        var info = ProfileValueReader.GetObject(pmc, "Info");
        var pmcQuests = ExtractPmcQuests(pmc);
        var traderInfos = ExtractTraderInfos(pmc);
        var taskConditionCounters = ExtractTaskConditionCounters(pmc);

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

        return new ProfileQuestProgress(
            ProfileId: profileId,
            Nickname: ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
            Side: ProfileValueReader.GetString(info, "Side") ?? string.Empty,
            Level: ProfileValueReader.GetInt(info, "Level"),
            QuestStatusById: questStatusById,
            CompletedByQuestId: completedByQuestId,
            TraderInfos: traderInfos,
            TaskConditionCounters: taskConditionCounters);
    }

    private static QuestStatusProfileDto BuildProfileDto(ProfileQuestProgress progress)
        => new(
            ProfileId: progress.ProfileId,
            Nickname: progress.Nickname,
            Side: progress.Side,
            Level: progress.Level);

    private static IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> ExtractPmcQuests(object? pmcData)
    {
        var quests = ProfileValueReader.GetObject(pmcData, "Quests");
        if (quests is IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> typedList)
        {
            return typedList;
        }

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

    internal static string ComputeStatusVersion(
        QuestStatusVersionKeys versionKeys,
        string profileId,
        string nickname,
        string side,
        int level,
        IReadOnlyList<QuestStatusTraderInfoDto> traderInfos,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByQuestId,
        IReadOnlyDictionary<string, int> taskConditionCounters,
        string indexVersion)
    {
        var canonical = new StringBuilder(16 * 1024);

        void Add(string s)
        {
            canonical.Append(s);
        }

        Add("IDX|");
        Add(indexVersion ?? string.Empty);
        Add("|");
        Add("P|");
        Add(profileId ?? string.Empty);
        Add("|");
        Add(nickname ?? string.Empty);
        Add("|");
        Add(side ?? string.Empty);
        Add("|");
        Add(level.ToString(CultureInfo.InvariantCulture));
        Add("|");

        foreach (var trader in traderInfos)
        {
            Add("T|");
            Add(trader.TraderId ?? string.Empty);
            Add("|");
            Add(trader.LoyaltyLevel.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(trader.SalesSum.ToString("R", CultureInfo.InvariantCulture));
            Add("|");
            Add(trader.Standing.ToString("R", CultureInfo.InvariantCulture));
            Add("|");
            Add(trader.NextResupply.ToString(CultureInfo.InvariantCulture));
            Add("|");
            Add(trader.Unlocked ? "1" : "0");
            Add("|");
            Add(trader.Disabled ? "1" : "0");
            Add(";");
        }

        foreach (var entry in questStatusById.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var questId = entry.Key ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId)
                || !versionKeys.QuestIds.Contains(questId)
                || entry.Value == QuestStatus.Locked)
            {
                continue;
            }

            Add("Q|");
            Add(questId);
            Add("|");

            Add(((int)entry.Value).ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        foreach (var entry in completedByQuestId.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var questId = entry.Key ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId)
                || !versionKeys.QuestIds.Contains(questId)
                || entry.Value.Count == 0)
            {
                continue;
            }

            Add("D|");
            Add(questId);
            Add("|");
            foreach (var conditionId in entry.Value
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                Add(conditionId);
                Add(",");
            }

            Add(";");
        }

        foreach (var entry in taskConditionCounters.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!versionKeys.ConditionIds.Contains(entry.Key))
            {
                continue;
            }

            Add("C|");
            Add(entry.Key);
            Add("|");
            Add(entry.Value.ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();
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

    internal sealed record ProfileQuestProgress(
        string ProfileId,
        string Nickname,
        string Side,
        int Level,
        IReadOnlyDictionary<string, QuestStatus> QuestStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> CompletedByQuestId,
        IReadOnlyList<QuestStatusTraderInfoDto> TraderInfos,
        IReadOnlyDictionary<string, int> TaskConditionCounters);

    internal sealed class PreparedStatusSnapshot
    {
        internal PreparedStatusSnapshot(
            ProfileQuestProgress progress,
            QuestTreeIndexResponseDto tree,
            QuestStatusVersionResponseDto version)
        {
            Progress = progress;
            Tree = tree;
            Version = version;
        }

        internal ProfileQuestProgress Progress { get; }

        internal QuestTreeIndexResponseDto Tree { get; }

        internal QuestStatusVersionResponseDto Version { get; }
    }
}
