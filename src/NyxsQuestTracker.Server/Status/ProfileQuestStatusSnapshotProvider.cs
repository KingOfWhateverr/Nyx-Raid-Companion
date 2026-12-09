using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Status;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using RepeatableQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.RepeatableQuest;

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
    private readonly JsonUtil? _jsonUtil;
    private readonly ObjectiveMapAssigner? _objectiveMapAssigner;
    private readonly SptDisplayNameResolver? _displayNameResolver;
    private readonly TraderLocaleResolver? _traderLocaleResolver;
    private readonly QuestIndexRewardExtractor? _rewardExtractor;
    private readonly MapLocaleResolver? _mapLocaleResolver;
    private readonly ISptLogger<NyxsQuestTrackerMod>? _logger;

    public ProfileQuestStatusSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        QuestStatusVersionCache statusVersionCache,
        QuestBoardSnapshotCache snapshotCache,
        JsonUtil? jsonUtil = null,
        ObjectiveMapAssigner? objectiveMapAssigner = null,
        SptDisplayNameResolver? displayNameResolver = null,
        TraderLocaleResolver? traderLocaleResolver = null,
        QuestIndexRewardExtractor? rewardExtractor = null,
        MapLocaleResolver? mapLocaleResolver = null,
        ISptLogger<NyxsQuestTrackerMod>? logger = null)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _statusVersionCache = statusVersionCache;
        _snapshotCache = snapshotCache;
        _jsonUtil = jsonUtil;
        _objectiveMapAssigner = objectiveMapAssigner;
        _displayNameResolver = displayNameResolver;
        _traderLocaleResolver = traderLocaleResolver;
        _rewardExtractor = rewardExtractor;
        _mapLocaleResolver = mapLocaleResolver;
        _logger = logger;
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
        var tree = _questIndexProvider.GetOrBuildTree(forceRebuild: false);
        var progress = BuildProfileProgress(profileId, pmc, tree);
        var versionKeys = _statusVersionCache.GetOrCreateVersionKeys(tree);
        var activeLocale = _displayNameResolver?.ActiveLocaleCode;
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
            tree.IndexVersion,
            progress.Experience,
            progress.AvailableAfterUnlockUnixByQuestId,
            progress.RepeatableQuests,
            activeLocale);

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
            taskConditionCounterByConditionId: progress.TaskConditionCounters,
            profileExperience: progress.Experience,
            availableAfterUnlockUnixByQuestId: progress.AvailableAfterUnlockUnixByQuestId,
            repeatableQuests: progress.RepeatableQuests);
    }

    private ProfileQuestProgress BuildProfileProgress(
        string profileId,
        object? pmc,
        QuestTreeIndexResponseDto? tree = null)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return new ProfileQuestProgress(
                string.Empty,
                string.Empty,
                string.Empty,
                0,
                0,
                new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<QuestStatusTraderInfoDto>(),
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<RepeatableQuestDto>());
        }

        var info = ProfileValueReader.GetObject(pmc, "Info");
        var experience = Math.Max(0L, ProfileValueReader.GetLong(info, "Experience"));
        var pmcQuests = ExtractPmcQuests(pmc);
        var traderInfos = ExtractTraderInfos(pmc);
        var taskConditionCounters = ExtractTaskConditionCounters(pmc);

        var questStatusById = new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase);
        var completedByQuestId = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
        var statusTimersByQuestId = new Dictionary<string, IReadOnlyDictionary<QuestStatus, long>>(StringComparer.OrdinalIgnoreCase);
        var pmcAvailableAfterByQuestId = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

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

            if (quest.StatusTimers is { Count: > 0 })
            {
                var timers = new Dictionary<QuestStatus, long>();
                foreach (var (statusKey, unixSeconds) in quest.StatusTimers)
                {
                    if (unixSeconds > 0)
                    {
                        timers[(QuestStatus)(int)statusKey] = (long)Math.Floor(unixSeconds);
                    }
                }

                if (timers.Count > 0)
                {
                    statusTimersByQuestId[questId] = timers;
                }
            }

            if (quest.AvailableAfter is > 0)
            {
                pmcAvailableAfterByQuestId[questId] = (long)Math.Floor(quest.AvailableAfter.Value);
            }
        }

        var availableAfterUnlockUnixByQuestId = ComputeAvailableAfterUnlockUnix(
            tree,
            questStatusById,
            statusTimersByQuestId,
            pmcAvailableAfterByQuestId);

        var repeatableQuests = ExtractRepeatableQuests(
            pmc,
            questStatusById,
            completedByQuestId,
            taskConditionCounters);

        return new ProfileQuestProgress(
            ProfileId: profileId,
            Nickname: ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
            Side: ProfileValueReader.GetString(info, "Side") ?? string.Empty,
            Level: ProfileValueReader.GetInt(info, "Level"),
            Experience: experience,
            QuestStatusById: questStatusById,
            CompletedByQuestId: completedByQuestId,
            TraderInfos: traderInfos,
            TaskConditionCounters: taskConditionCounters,
            AvailableAfterUnlockUnixByQuestId: availableAfterUnlockUnixByQuestId,
            RepeatableQuests: repeatableQuests);
    }

    private static QuestStatusProfileDto BuildProfileDto(ProfileQuestProgress progress)
        => new(
            ProfileId: progress.ProfileId,
            Nickname: progress.Nickname,
            Side: progress.Side,
            Level: progress.Level,
            Experience: progress.Experience);

    private static IReadOnlyDictionary<string, long> ComputeAvailableAfterUnlockUnix(
        QuestTreeIndexResponseDto? tree,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyDictionary<QuestStatus, long>> statusTimersByQuestId,
        IReadOnlyDictionary<string, long> pmcAvailableAfterByQuestId)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (tree?.Traders is null)
        {
            foreach (var (questId, directUnix) in pmcAvailableAfterByQuestId)
            {
                if (directUnix > 0
                    && questStatusById.TryGetValue(questId, out var status)
                    && status == QuestStatus.AvailableAfter)
                {
                    result[questId] = directUnix;
                }
            }

            return result;
        }

        foreach (var quest in tree.Traders.SelectMany(static trader => trader.Quests))
        {
            if (string.IsNullOrWhiteSpace(quest.QuestId))
            {
                continue;
            }

            if (!questStatusById.TryGetValue(quest.QuestId, out var status) || status != QuestStatus.AvailableAfter)
            {
                continue;
            }

            if (pmcAvailableAfterByQuestId.TryGetValue(quest.QuestId, out var directUnix) && directUnix > 0)
            {
                result[quest.QuestId] = directUnix;
                continue;
            }

            if (quest.UnlockedBy is not { Count: > 0 })
            {
                continue;
            }

            long? maxUnlockUnix = null;
            foreach (var link in quest.UnlockedBy)
            {
                if (link.AvailableAfterSeconds is not > 0
                    || string.IsNullOrWhiteSpace(link.SourceQuestId)
                    || !statusTimersByQuestId.TryGetValue(link.SourceQuestId, out var prereqTimers))
                {
                    continue;
                }

                var prereqTimerUnix = ResolvePrerequisiteTimerUnix(
                    link,
                    questStatusById,
                    prereqTimers);
                if (!prereqTimerUnix.HasValue || prereqTimerUnix.Value <= 0)
                {
                    continue;
                }

                var candidate = prereqTimerUnix.Value + link.AvailableAfterSeconds.Value;
                maxUnlockUnix = maxUnlockUnix.HasValue
                    ? Math.Max(maxUnlockUnix.Value, candidate)
                    : candidate;
            }

            if (maxUnlockUnix is > 0)
            {
                result[quest.QuestId] = maxUnlockUnix.Value;
            }
        }

        return result;
    }

    private static long? ResolvePrerequisiteTimerUnix(
        QuestLinkDtoV2 link,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<QuestStatus, long> prereqTimers)
    {
        if (questStatusById.TryGetValue(link.SourceQuestId, out var prereqStatus)
            && prereqTimers.TryGetValue(prereqStatus, out var currentTimer)
            && currentTimer > 0
            && (link.TargetStatuses is null
                || link.TargetStatuses.Count == 0
                || link.TargetStatuses.Contains((int)prereqStatus)))
        {
            return currentTimer;
        }

        if (link.TargetStatuses is { Count: > 0 })
        {
            long? best = null;
            foreach (var statusInt in link.TargetStatuses)
            {
                if (prereqTimers.TryGetValue((QuestStatus)statusInt, out var ts) && ts > 0)
                {
                    best = best.HasValue ? Math.Max(best.Value, ts) : ts;
                }
            }

            if (best.HasValue)
            {
                return best.Value;
            }
        }

        foreach (var fallbackStatus in new[] { QuestStatus.Success, QuestStatus.AvailableForFinish, QuestStatus.Started })
        {
            if (prereqTimers.TryGetValue(fallbackStatus, out var ts) && ts > 0)
            {
                return ts;
            }
        }

        return null;
    }

    private IReadOnlyList<RepeatableQuestDto> ExtractRepeatableQuests(
        object? pmc,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByQuestId,
        IReadOnlyDictionary<string, int> taskConditionCounters)
    {
        var results = new List<RepeatableQuestDto>();

        foreach (var (group, category, rq) in RepeatableQuestConditionReader.EnumerateActiveQuests(pmc))
        {
            try
            {
                var questId = rq.Id.ToString();
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                var traderId = rq.TraderId.ToString();
                var traderName = ResolveTraderDisplayName(traderId);
                var title = ResolveRepeatableTitle(questId, rq);
                var status = ResolveRepeatableQuestStatus(questId, rq, questStatusById);
                long? endTimeUnix = group.EndTime is > 0 ? group.EndTime.Value : null;

                var rewards = ExtractRepeatableRewards(rq, traderId);
                var xpReward = 0;
                foreach (var reward in rewards)
                {
                    if (string.Equals(reward.Type, "Experience", StringComparison.OrdinalIgnoreCase)
                        && reward.Amount is > 0)
                    {
                        xpReward += reward.Amount.Value;
                    }
                }

                var completedSet = completedByQuestId.TryGetValue(questId, out var completedList)
                    ? new HashSet<string>(completedList, StringComparer.OrdinalIgnoreCase)
                    : null;

                var objectives = ExtractRepeatableObjectives(
                    questId,
                    rq,
                    status,
                    completedSet,
                    taskConditionCounters);

                results.Add(new RepeatableQuestDto(
                    QuestId: questId,
                    Category: category,
                    TraderId: traderId,
                    TraderName: traderName,
                    Title: title,
                    Status: status,
                    EndTimeUnix: endTimeUnix,
                    XpReward: xpReward,
                    Rewards: rewards,
                    Objectives: objectives));
            }
            catch (Exception ex)
            {
                _logger?.Warning($"[Nyx''s Quest Tracker] Failed to extract repeatable quest: {ex.Message}");
            }
        }

        return results;
    }

    private string ResolveTraderDisplayName(string traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return string.Empty;
        }

        if (_traderLocaleResolver is not null)
        {
            var nick = _traderLocaleResolver.GetNickname(traderId);
            if (!string.IsNullOrWhiteSpace(nick))
            {
                return nick;
            }
        }

        return _displayNameResolver?.TraderNameOrId(traderId) ?? traderId;
    }

    private string ResolveRepeatableTitle(string questId, RepeatableQuest rq)
    {
        var rawName = rq.Name?.Trim();
        var rawQuestName = rq.QuestName?.Trim();

        if (!string.IsNullOrWhiteSpace(rawName)
            && _displayNameResolver is not null
            && _displayNameResolver.TryGetGlobalLocaleValue(rawName, out var directLocale)
            && !string.IsNullOrWhiteSpace(directLocale))
        {
            return directLocale.Trim();
        }

        if (_displayNameResolver is not null)
        {
            var candidate = _displayNameResolver.QuestNameOrId(questId, rawName ?? rawQuestName);
            if (!string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, questId, StringComparison.OrdinalIgnoreCase)
                && !LooksLikeUnresolvedRepeatableName(candidate))
            {
                return candidate;
            }
        }

        if (!string.IsNullOrWhiteSpace(rawName) && !LooksLikeUnresolvedRepeatableName(rawName))
        {
            return rawName;
        }

        if (!string.IsNullOrWhiteSpace(rawQuestName) && !LooksLikeUnresolvedRepeatableName(rawQuestName))
        {
            return rawQuestName;
        }

        var typeKey = $"DailyQuestName/{rq.Type}";
        if (_displayNameResolver is not null
            && _displayNameResolver.TryGetGlobalLocaleValue(typeKey, out var typeTitle)
            && !string.IsNullOrWhiteSpace(typeTitle))
        {
            return typeTitle.Trim();
        }

        return rq.Type.ToString() switch
        {
            "Elimination" => "Elimination",
            "Completion" => "Find and transfer",
            "Exploration" => "Exit the location",
            "PickUp" => "Find and extract",
            var other => other,
        };
    }

    private static bool LooksLikeUnresolvedRepeatableName(string value)
    {
        if (value.Contains('{') || value.Contains('}'))
        {
            return true;
        }

        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3
            && string.Equals(parts[1], "name", StringComparison.OrdinalIgnoreCase)
            && parts[0].Length >= 20 && parts[0].All(Uri.IsHexDigit)
            && parts[2].Length >= 20 && parts[2].All(Uri.IsHexDigit);
    }

    private static QuestStatus ResolveRepeatableQuestStatus(
        string questId,
        RepeatableQuest rq,
        IReadOnlyDictionary<string, QuestStatus> questStatusById)
    {
        if (questStatusById.TryGetValue(questId, out var pmcStatus))
        {
            return pmcStatus;
        }

        if (rq.QuestStatus?.Status is int nestedStatus && Enum.IsDefined(typeof(QuestStatus), nestedStatus))
        {
            return (QuestStatus)nestedStatus;
        }

        if (rq.SptStatus.HasValue)
        {
            return (QuestStatus)(int)rq.SptStatus.Value;
        }

        if (rq.Status is int rawStatus && rawStatus > 0 && Enum.IsDefined(typeof(QuestStatus), rawStatus))
        {
            return (QuestStatus)rawStatus;
        }

        return QuestStatus.AvailableForStart;
    }

    private IReadOnlyList<QuestRewardDto> ExtractRepeatableRewards(RepeatableQuest rq, string traderId)
    {
        if (_rewardExtractor is null || rq.Rewards is null || rq.Rewards.Count == 0)
        {
            return Array.Empty<QuestRewardDto>();
        }

        var questPayload = new { rewards = rq.Rewards };
        var questJson = RepeatableQuestConditionReader.SerializeToJsonElement(questPayload, _jsonUtil);
        return _rewardExtractor.ExtractQuestSuccessRewards(questJson, traderId);
    }

    private IReadOnlyList<RepeatableQuestObjectiveDto> ExtractRepeatableObjectives(
        string questId,
        RepeatableQuest rq,
        QuestStatus questStatus,
        HashSet<string>? completedSet,
        IReadOnlyDictionary<string, int> taskConditionCounters)
    {
        var (finishRoots, flattened) = RepeatableQuestConditionReader.FlattenAvailableForFinish(rq, _jsonUtil);
        if (flattened.Count == 0)
        {
            return Array.Empty<RepeatableQuestObjectiveDto>();
        }

        var results = new List<RepeatableQuestObjectiveDto>();

        foreach (var obj in flattened)
        {
            foreach (var leaf in obj.Leaves)
            {
                var map = ResolveRepeatableLeafMap(questId, leaf, rq.Location);

                var requiredItems = leaf.RequiredItems;
                if (requiredItems is { Count: > 0 } && _displayNameResolver is not null)
                {
                    requiredItems = requiredItems
                        .Select(req => req.TargetItemTpls.Count > 0
                            ? req with { TargetItemLabels = _displayNameResolver.ItemNamesOrTpls(req.TargetItemTpls) }
                            : req)
                        .ToArray();
                }

                var raidConstraints = QuestIndexBuilder.LocalizeRaidConstraints(leaf.RaidConstraints, _displayNameResolver);

                var requiredCount = leaf.RequiredCount
                    ?? SumRequiredItemQuantities(requiredItems)
                    ?? RepeatableQuestConditionReader.TryGetCounterCreatorValue(finishRoots, obj.RootConditionId)
                    ?? 0;

                var isCompletedCondition = completedSet is not null
                    && ((!string.IsNullOrWhiteSpace(leaf.ConditionId) && completedSet.Contains(leaf.ConditionId))
                        || (!string.IsNullOrWhiteSpace(obj.RootConditionId) && completedSet.Contains(obj.RootConditionId)));

                ObjectiveProgressState state;
                int currentCount;
                if (questStatus is QuestStatus.Success or QuestStatus.AvailableForFinish || isCompletedCondition)
                {
                    state = ObjectiveProgressState.Complete;
                    currentCount = requiredCount > 0 ? requiredCount : 1;
                }
                else
                {
                    var rawCount = 0;
                    if (!string.IsNullOrWhiteSpace(leaf.ConditionId)
                        && taskConditionCounters.TryGetValue(leaf.ConditionId, out var byLeafId))
                    {
                        rawCount = byLeafId;
                    }
                    else if (!string.IsNullOrWhiteSpace(obj.RootConditionId)
                             && taskConditionCounters.TryGetValue(obj.RootConditionId, out var byRootId))
                    {
                        rawCount = byRootId;
                    }

                    if (rawCount < 0)
                    {
                        rawCount = 0;
                    }

                    currentCount = requiredCount > 0 ? Math.Min(rawCount, requiredCount) : rawCount;

                    if (requiredCount > 0 && currentCount >= requiredCount && questStatus != QuestStatus.Locked)
                    {
                        state = ObjectiveProgressState.Complete;
                    }
                    else if (questStatus == QuestStatus.Started)
                    {
                        state = ObjectiveProgressState.InProgress;
                    }
                    else
                    {
                        state = ObjectiveProgressState.Unknown;
                    }
                }

                var text = ResolveRepeatableObjectiveText(
                    leaf,
                    obj.RootConditionId,
                    map,
                    requiredCount,
                    requiredItems);

                results.Add(new RepeatableQuestObjectiveDto(
                    ObjectiveId: $"{questId}:{leaf.ConditionId}",
                    ConditionId: leaf.ConditionId,
                    ConditionType: leaf.ConditionType,
                    Text: text,
                    Map: map,
                    RequiredCount: requiredCount,
                    CurrentCount: currentCount,
                    State: state,
                    RequiredItems: requiredItems,
                    RaidConstraints: raidConstraints));
            }
        }

        return results;
    }

    private MapRefDto? ResolveRepeatableLeafMap(string questId, QuestIndexObjectiveLeafDto leaf, string? dbLocation)
    {
        var map = _objectiveMapAssigner is not null
            ? _objectiveMapAssigner.ResolveMap(questId, leaf, dbLocation)
            : ObjectiveMapTables.Unresolved();

        if (map.Source == MapSource.Unresolved)
        {
            var type = (leaf.ConditionType ?? string.Empty).Trim();
            if ((type.Equals("Kills", StringComparison.OrdinalIgnoreCase)
                 || type.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase))
                && string.IsNullOrWhiteSpace(leaf.ZoneId))
            {
                map = ObjectiveMapTables.AnyLocation();
            }
            else if (!string.IsNullOrWhiteSpace(dbLocation)
                     && string.Equals(dbLocation.Trim(), "any", StringComparison.OrdinalIgnoreCase))
            {
                map = ObjectiveMapTables.AnyLocation();
            }
        }

        return QuestIndexBuilder.NormalizeMapRef(map, _mapLocaleResolver);
    }

    private string ResolveRepeatableObjectiveText(
        QuestIndexObjectiveLeafDto leaf,
        string rootConditionId,
        MapRefDto? map,
        int requiredCount,
        IReadOnlyList<QuestItemRequirementDto>? requiredItems)
    {
        if (_displayNameResolver is not null)
        {
            var (_, locText) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(leaf.ConditionId);
            if (string.IsNullOrWhiteSpace(locText) && !string.IsNullOrWhiteSpace(rootConditionId))
            {
                (_, locText) = _displayNameResolver.ResolveObjectiveLocaleBestEffort(rootConditionId);
            }

            if (!string.IsNullOrWhiteSpace(locText))
            {
                return FormatRepeatableLocaleText(locText.Trim(), requiredCount);
            }
        }

        return BuildSyntheticRepeatableObjectiveText(leaf, map, requiredCount, requiredItems);
    }

    private static string FormatRepeatableLocaleText(string text, int requiredCount)
    {
        if (requiredCount > 0 && text.Contains("{0}", StringComparison.Ordinal))
        {
            try
            {
                return string.Format(CultureInfo.InvariantCulture, text, requiredCount);
            }
            catch (FormatException)
            {
                return text.Replace("{0}", requiredCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            }
        }

        return text;
    }

    private static string BuildSyntheticRepeatableObjectiveText(
        QuestIndexObjectiveLeafDto leaf,
        MapRefDto? map,
        int requiredCount,
        IReadOnlyList<QuestItemRequirementDto>? requiredItems)
    {
        var type = (leaf.ConditionType ?? string.Empty).Trim();
        var concreteMapName = map is not null
            && !string.IsNullOrWhiteSpace(map.Name)
            && !string.Equals(map.Id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            && map.Source != MapSource.Unresolved
            ? map.Name
            : null;

        if (type.Equals("Kills", StringComparison.OrdinalIgnoreCase))
        {
            var targetLabel = FormatKillTargetLabel(leaf);
            var baseText = requiredCount > 0
                ? $"Eliminate {requiredCount} {targetLabel}"
                : $"Eliminate {targetLabel}";
            return concreteMapName is not null ? $"{baseText} on {concreteMapName}" : baseText;
        }

        if (type.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase)
            || type.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
            || type.Equals("CollectItem", StringComparison.OrdinalIgnoreCase))
        {
            var verb = type.Equals("FindItem", StringComparison.OrdinalIgnoreCase)
                || type.Equals("CollectItem", StringComparison.OrdinalIgnoreCase)
                ? "Find"
                : "Hand over";
            var req = requiredItems is { Count: > 0 } ? requiredItems[0] : null;
            var itemLabel = req is not null
                ? string.Join(" / ", req.TargetItemLabels ?? req.TargetItemTpls)
                : string.Empty;
            var qty = requiredCount > 0 ? requiredCount : req?.Quantity ?? 1;
            var fir = req?.FoundInRaid == true ? " (Found in raid)" : string.Empty;
            return !string.IsNullOrWhiteSpace(itemLabel)
                ? $"{verb} {qty} x {itemLabel}{fir}"
                : $"{verb} {qty} item(s){fir}";
        }

        if (type.Equals("ExitStatus", StringComparison.OrdinalIgnoreCase)
            || type.Equals("ExitName", StringComparison.OrdinalIgnoreCase))
        {
            var locPart = concreteMapName ?? "any location";
            var exitPart = !string.IsNullOrWhiteSpace(leaf.ExitName) ? $" via {leaf.ExitName.Trim()}" : string.Empty;
            var countPart = requiredCount > 1 ? $" ({requiredCount}x)" : string.Empty;
            return $"Survive and extract on {locPart}{exitPart}{countPart}";
        }

        if (!string.IsNullOrWhiteSpace(leaf.ObjectiveText)
            && !leaf.ObjectiveText.StartsWith("Counter:", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(leaf.ObjectiveText, "Counter-based failure condition", StringComparison.OrdinalIgnoreCase))
        {
            return leaf.ObjectiveText.Trim();
        }

        return string.IsNullOrWhiteSpace(type) ? leaf.ConditionId : type;
    }

    private static string FormatKillTargetLabel(QuestIndexObjectiveLeafDto leaf)
    {
        if (leaf.BotRoles is { Count: > 0 })
        {
            var roles = leaf.BotRoles
                .Where(static r => !string.IsNullOrWhiteSpace(r))
                .Select(QuestIndexBuilder.FormatBotRoleLabel)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (roles.Length > 0)
            {
                return string.Join(", ", roles);
            }
        }

        return (leaf.Target ?? string.Empty).Trim() switch
        {
            "Savage" => "Scavs",
            "Pmc" or "AnyPmc" => "PMC operatives",
            "Usec" => "USEC operatives",
            "Bear" => "BEAR operatives",
            "Any" or "" => "any targets",
            var other => other,
        };
    }

    private static int? SumRequiredItemQuantities(IReadOnlyList<QuestItemRequirementDto>? requiredItems)
    {
        if (requiredItems is not { Count: > 0 })
        {
            return null;
        }

        var sum = 0;
        foreach (var req in requiredItems)
        {
            if (req.Quantity > 0)
            {
                sum += req.Quantity;
            }
        }

        return sum > 0 ? sum : null;
    }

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
        string indexVersion,
        long experience = 0,
        IReadOnlyDictionary<string, long>? availableAfterUnlockUnixByQuestId = null,
        IReadOnlyList<RepeatableQuestDto>? repeatableQuests = null,
        string? localeCode = null)
    {
        var canonical = new StringBuilder(16 * 1024);

        void Add(string s)
        {
            canonical.Append(s);
        }

        Add("IDX|");
        Add(indexVersion ?? string.Empty);
        Add("|");
        if (!string.IsNullOrWhiteSpace(localeCode))
        {
            Add("LOC|");
            Add(localeCode.Trim());
            Add("|");
        }
        Add("P|");
        Add(profileId ?? string.Empty);
        Add("|");
        Add(nickname ?? string.Empty);
        Add("|");
        Add(side ?? string.Empty);
        Add("|");
        Add(level.ToString(CultureInfo.InvariantCulture));
        Add("|");
        if (experience > 0)
        {
            Add("XP|");
            Add(experience.ToString(CultureInfo.InvariantCulture));
            Add("|");
        }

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

        if (availableAfterUnlockUnixByQuestId is { Count: > 0 })
        {
            foreach (var entry in availableAfterUnlockUnixByQuestId.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || !versionKeys.QuestIds.Contains(entry.Key))
                {
                    continue;
                }

                Add("A|");
                Add(entry.Key);
                Add("|");
                Add(entry.Value.ToString(CultureInfo.InvariantCulture));
                Add(";");
            }
        }

        if (repeatableQuests is { Count: > 0 })
        {
            foreach (var rq in repeatableQuests
                         .OrderBy(static q => q.Category, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static q => q.QuestId, StringComparer.OrdinalIgnoreCase))
            {
                Add("R|");
                Add(rq.QuestId);
                Add("|");
                Add(rq.Category);
                Add("|");
                Add(((int)rq.Status).ToString(CultureInfo.InvariantCulture));
                Add("|");
                Add(rq.EndTimeUnix?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
                Add("|");
                Add(rq.Title);
                Add("|");
                foreach (var obj in rq.Objectives)
                {
                    Add(obj.ConditionId);
                    Add(":");
                    Add(obj.CurrentCount.ToString(CultureInfo.InvariantCulture));
                    Add(":");
                    Add(((int)obj.State).ToString(CultureInfo.InvariantCulture));
                    Add(",");
                }

                Add(";");
            }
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
        long Experience,
        IReadOnlyDictionary<string, QuestStatus> QuestStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> CompletedByQuestId,
        IReadOnlyList<QuestStatusTraderInfoDto> TraderInfos,
        IReadOnlyDictionary<string, int> TaskConditionCounters,
        IReadOnlyDictionary<string, long> AvailableAfterUnlockUnixByQuestId,
        IReadOnlyList<RepeatableQuestDto> RepeatableQuests);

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
