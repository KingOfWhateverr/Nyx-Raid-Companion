using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using RepeatableQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.RepeatableQuest;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileTaskStatusSnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly TaskIndexProvider _taskIndexProvider;
    private readonly TaskStatusVersionCache _statusVersionCache;
    private readonly RaidBoardSnapshotCache _snapshotCache;
    private readonly JsonUtil? _jsonUtil;
    private readonly ObjectiveMapAssigner? _objectiveMapAssigner;
    private readonly SptDisplayNameResolver? _displayNameResolver;
    private readonly TraderLocaleResolver? _traderLocaleResolver;
    private readonly TaskIndexRewardExtractor? _rewardExtractor;
    private readonly MapLocaleResolver? _mapLocaleResolver;
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;

    public ProfileTaskStatusSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        TaskIndexProvider taskIndexProvider,
        TaskStatusVersionCache statusVersionCache,
        RaidBoardSnapshotCache snapshotCache,
        JsonUtil? jsonUtil = null,
        ObjectiveMapAssigner? objectiveMapAssigner = null,
        SptDisplayNameResolver? displayNameResolver = null,
        TraderLocaleResolver? traderLocaleResolver = null,
        TaskIndexRewardExtractor? rewardExtractor = null,
        MapLocaleResolver? mapLocaleResolver = null,
        ISptLogger<NyxRaidCompanionMod>? logger = null)
    {
        _profileResolver = profileResolver;
        _taskIndexProvider = taskIndexProvider;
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

    public TaskStatusVersionResponseDto BuildStatusVersion(string? requestedProfileId = null)
    {
        return BuildStatusVersion(PrepareStatusSnapshot(requestedProfileId));
    }

    internal TaskStatusVersionResponseDto BuildStatusVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildStatusVersion(PrepareStatusSnapshot(resolved, tree));

    internal PreparedStatusSnapshot PrepareStatusSnapshot(string? requestedProfileId = null)
        => PrepareStatusSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    private PreparedStatusSnapshot PrepareStatusSnapshot(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto? tree)
    {
        return _snapshotCache.GetOrCreate(
            "status",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => PrepareStatusSnapshotCore(resolved, tree ?? _taskIndexProvider.GetOrBuildTree()),
            cached => tree is null || cached.Version.IndexVersion == tree.IndexVersion);
    }

    private PreparedStatusSnapshot PrepareStatusSnapshotCore(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
    {
        var versionKeys = _statusVersionCache.GetOrCreateVersionKeys(tree);
        var progress = BuildProfileProgress(resolved, versionKeys.TaskLookup);
        var liveProgress = BuildLiveProgress(resolved, tree, progress);
        var activeLocale = _displayNameResolver?.ActiveLocaleCode;
        var statusVersion = ComputeStatusVersion(
            versionKeys,
            progress.ProfileId,
            progress.Nickname,
            progress.Side,
            progress.Level,
            progress.TraderInfos,
            progress.TaskStatusById,
            progress.CompletedByTaskId,
            progress.TaskConditionCounters,
            tree.IndexVersion,
            progress.Experience,
            progress.AvailableAfterUnlockUnixByTaskId,
            progress.RepeatableTasks,
            activeLocale,
            liveProgress);

        var version = new TaskStatusVersionResponseDto(
            ApiVersion: ApiVersion,
            IndexVersion: tree.IndexVersion,
            StatusVersion: statusVersion,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Profile: resolved.Profile);

        return new PreparedStatusSnapshot(progress, tree, version, liveProgress);
    }

    internal static TaskStatusVersionResponseDto BuildStatusVersion(PreparedStatusSnapshot prepared)
        => prepared.Version;

    public TaskStatusUnchangedResponseDto BuildUnchangedStatus(TaskStatusVersionResponseDto version)
        => new(
            ApiVersion: version.ApiVersion,
            IndexVersion: version.IndexVersion,
            StatusVersion: version.StatusVersion,
            GeneratedAtUtc: version.GeneratedAtUtc,
            Unchanged: true,
            Profile: version.Profile);

    public TaskStatusResponseDto BuildStatusSnapshot(string? requestedProfileId = null)
    {
        return BuildStatusSnapshot(PrepareStatusSnapshot(requestedProfileId));
    }

    internal TaskStatusResponseDto BuildStatusSnapshot(PreparedStatusSnapshot prepared)
    {
        var progress = prepared.Progress;
        var projection = _statusVersionCache.GetOrCreateProjection(prepared.Tree);

        return TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: ApiVersion,
            statusVersion: prepared.Version.StatusVersion,
            generatedAtUtc: DateTimeOffset.UtcNow,
            profileId: progress.ProfileId,
            profileNickname: progress.Nickname,
            profileSide: progress.Side,
            profileLevel: progress.Level,
            traderInfos: progress.TraderInfos,
            taskStatusById: progress.TaskStatusById,
            completedConditionIdsByTaskId: progress.CompletedByTaskId,
            taskConditionCounterByConditionId: progress.TaskConditionCounters,
            profileExperience: progress.Experience,
            availableAfterUnlockUnixByTaskId: progress.AvailableAfterUnlockUnixByTaskId,
            repeatableTasks: progress.RepeatableTasks,
            resolveLiveProgress: (taskId, conditionId) =>
                prepared.LiveProgress.TryGetValue((taskId, conditionId), out var live) ? live : null);
    }

    private Dictionary<(string TaskId, string ConditionId), TaskLiveProgress> BuildLiveProgress(
        SelectedPmcProfileResult resolved,
        TaskTreeIndexResponseDto tree,
        ProfileTaskProgress progress)
    {
        var results = new Dictionary<(string, string), TaskLiveProgress>();
        if (!_taskIndexProvider.TryGetCached(out var index) || index.IndexVersion != tree.IndexVersion)
        {
            return results;
        }

        var liveState = new PmcLiveConditionState(resolved, progress.TraderInfos, progress.TaskStatusById);
        foreach (var task in index.Tasks)
        {
            foreach (var objective in task.Objectives)
            {
                foreach (var leaf in objective.Leaves)
                {
                    if (leaf.LiveCondition is { } condition && leaf.ConditionType is { } type
                        && liveState.Evaluate(type, condition) is { } live)
                    {
                        results.TryAdd((task.TaskId, leaf.ConditionId), live);
                    }
                }
            }
        }

        return results;
    }

    private ProfileTaskProgress BuildProfileProgress(
        SelectedPmcProfileResult resolved,
        IReadOnlyDictionary<string, TaskBranchDto> taskLookup)
    {
        var profileId = resolved.ProfileId;
        var pmc = resolved.PmcData;
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return new ProfileTaskProgress(
                string.Empty,
                string.Empty,
                string.Empty,
                0,
                0,
                new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<TaskStatusTraderInfoDto>(),
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<RepeatableTaskDto>());
        }

        var profile = resolved.Profile;
        var pmcTasks = ExtractPmcTasks(pmc);
        var traderInfos = PmcProfileReader.ExtractTraderInfos(pmc);
        var taskConditionCounters = PmcProfileReader.ExtractTaskConditionCounters(pmc);

        var taskStatusById = new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase);
        var completedByTaskId = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
        var statusTimersByTaskId = new Dictionary<string, IReadOnlyDictionary<TaskStatus, long>>(StringComparer.OrdinalIgnoreCase);
        var pmcAvailableAfterByTaskId = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var task in pmcTasks)
        {
            var taskId = task.QId.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(taskId))
            {
                continue;
            }

            taskStatusById[taskId] = (TaskStatus)(int)task.Status;

            var completed = (task.CompletedConditions ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            completedByTaskId[taskId] = completed;

            if (task.StatusTimers is { Count: > 0 })
            {
                var timers = new Dictionary<TaskStatus, long>();
                foreach (var (statusKey, unixSeconds) in task.StatusTimers)
                {
                    if (unixSeconds > 0)
                    {
                        timers[(TaskStatus)(int)statusKey] = (long)Math.Floor(unixSeconds);
                    }
                }

                if (timers.Count > 0)
                {
                    statusTimersByTaskId[taskId] = timers;
                }
            }

            if (task.AvailableAfter is > 0)
            {
                pmcAvailableAfterByTaskId[taskId] = (long)Math.Floor(task.AvailableAfter.Value);
            }
        }

        var availableAfterUnlockUnixByTaskId = ComputeAvailableAfterUnlockUnix(
            taskLookup,
            taskStatusById,
            statusTimersByTaskId,
            pmcAvailableAfterByTaskId);

        var repeatableTasks = ExtractRepeatableTasks(
            pmc,
            taskStatusById,
            completedByTaskId,
            taskConditionCounters);

        return new ProfileTaskProgress(
            ProfileId: profileId,
            Nickname: profile.Nickname,
            Side: profile.Side,
            Level: profile.Level,
            Experience: profile.Experience,
            TaskStatusById: taskStatusById,
            CompletedByTaskId: completedByTaskId,
            TraderInfos: traderInfos,
            TaskConditionCounters: taskConditionCounters,
            AvailableAfterUnlockUnixByTaskId: availableAfterUnlockUnixByTaskId,
            RepeatableTasks: repeatableTasks);
    }

    private static IReadOnlyDictionary<string, long> ComputeAvailableAfterUnlockUnix(
        IReadOnlyDictionary<string, TaskBranchDto> taskLookup,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById,
        IReadOnlyDictionary<string, IReadOnlyDictionary<TaskStatus, long>> statusTimersByTaskId,
        IReadOnlyDictionary<string, long> pmcAvailableAfterByTaskId)
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var (taskId, status) in taskStatusById)
        {
            if (status != TaskStatus.AvailableAfter || !taskLookup.TryGetValue(taskId, out var task))
            {
                continue;
            }

            if (pmcAvailableAfterByTaskId.TryGetValue(task.TaskId, out var directUnix) && directUnix > 0)
            {
                result[task.TaskId] = directUnix;
                continue;
            }

            if (task.UnlockedBy is not { Count: > 0 })
            {
                continue;
            }

            long? maxUnlockUnix = null;
            foreach (var link in task.UnlockedBy)
            {
                if (link.AvailableAfterSeconds is not > 0
                    || string.IsNullOrWhiteSpace(link.SourceTaskId)
                    || !statusTimersByTaskId.TryGetValue(link.SourceTaskId, out var prereqTimers))
                {
                    continue;
                }

                var prereqTimerUnix = ResolvePrerequisiteTimerUnix(
                    link,
                    taskStatusById,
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
                result[task.TaskId] = maxUnlockUnix.Value;
            }
        }

        return result;
    }

    private static long? ResolvePrerequisiteTimerUnix(
        TaskLinkDtoV2 link,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById,
        IReadOnlyDictionary<TaskStatus, long> prereqTimers)
    {
        if (taskStatusById.TryGetValue(link.SourceTaskId, out var prereqStatus)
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
                if (prereqTimers.TryGetValue((TaskStatus)statusInt, out var ts) && ts > 0)
                {
                    best = best.HasValue ? Math.Max(best.Value, ts) : ts;
                }
            }

            if (best.HasValue)
            {
                return best.Value;
            }
        }

        foreach (var fallbackStatus in new[] { TaskStatus.Success, TaskStatus.AvailableForFinish, TaskStatus.Started })
        {
            if (prereqTimers.TryGetValue(fallbackStatus, out var ts) && ts > 0)
            {
                return ts;
            }
        }

        return null;
    }

    private IReadOnlyList<RepeatableTaskDto> ExtractRepeatableTasks(
        object? pmc,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByTaskId,
        IReadOnlyDictionary<string, int> taskConditionCounters)
    {
        var results = new List<RepeatableTaskDto>();

        foreach (var (group, category, rq) in RepeatableTaskConditionReader.EnumerateActiveTasks(pmc))
        {
            try
            {
                var taskId = rq.Id.ToString();
                if (string.IsNullOrWhiteSpace(taskId))
                {
                    continue;
                }

                var traderId = rq.TraderId.ToString();
                var traderName = ResolveTraderDisplayName(traderId);
                var title = ResolveRepeatableTitle(taskId, rq);
                var status = ResolveRepeatableTaskStatus(taskId, rq, taskStatusById);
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

                var completedSet = completedByTaskId.TryGetValue(taskId, out var completedList)
                    ? new HashSet<string>(completedList, StringComparer.OrdinalIgnoreCase)
                    : null;

                var objectives = ExtractRepeatableObjectives(
                    taskId,
                    rq,
                    status,
                    completedSet,
                    taskConditionCounters);

                results.Add(new RepeatableTaskDto(
                    TaskId: taskId,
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
                _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed to extract repeatable task: {ex.Message}");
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

    private string ResolveRepeatableTitle(string taskId, RepeatableQuest rq)
    {
        var rawName = rq.Name?.Trim();
        var rawTaskName = rq.QuestName?.Trim();

        if (!string.IsNullOrWhiteSpace(rawName)
            && _displayNameResolver is not null
            && _displayNameResolver.TryGetGlobalLocaleValue(rawName, out var directLocale)
            && !string.IsNullOrWhiteSpace(directLocale))
        {
            return directLocale.Trim();
        }

        if (_displayNameResolver is not null)
        {
            var candidate = _displayNameResolver.TaskNameOrId(taskId, rawName ?? rawTaskName);
            if (!string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, taskId, StringComparison.OrdinalIgnoreCase)
                && !LooksLikeUnresolvedRepeatableName(candidate))
            {
                return candidate;
            }
        }

        if (!string.IsNullOrWhiteSpace(rawName) && !LooksLikeUnresolvedRepeatableName(rawName))
        {
            return rawName;
        }

        if (!string.IsNullOrWhiteSpace(rawTaskName) && !LooksLikeUnresolvedRepeatableName(rawTaskName))
        {
            return rawTaskName;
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

    private static TaskStatus ResolveRepeatableTaskStatus(
        string taskId,
        RepeatableQuest rq,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById)
    {
        if (taskStatusById.TryGetValue(taskId, out var pmcStatus))
        {
            return pmcStatus;
        }

        if (rq.QuestStatus?.Status is int nestedStatus && Enum.IsDefined(typeof(TaskStatus), nestedStatus))
        {
            return (TaskStatus)nestedStatus;
        }

        if (rq.SptStatus.HasValue)
        {
            return (TaskStatus)(int)rq.SptStatus.Value;
        }

        if (rq.Status is int rawStatus && rawStatus > 0 && Enum.IsDefined(typeof(TaskStatus), rawStatus))
        {
            return (TaskStatus)rawStatus;
        }

        return TaskStatus.AvailableForStart;
    }

    private IReadOnlyList<TaskRewardDto> ExtractRepeatableRewards(RepeatableQuest rq, string traderId)
    {
        if (_rewardExtractor is null || rq.Rewards is null || rq.Rewards.Count == 0)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var taskPayload = new { rewards = rq.Rewards };
        var taskJson = RepeatableTaskConditionReader.SerializeToJsonElement(taskPayload, _jsonUtil);
        return _rewardExtractor.ExtractTaskSuccessRewards(taskJson, traderId);
    }

    private IReadOnlyList<RepeatableTaskObjectiveDto> ExtractRepeatableObjectives(
        string taskId,
        RepeatableQuest rq,
        TaskStatus taskStatus,
        HashSet<string>? completedSet,
        IReadOnlyDictionary<string, int> taskConditionCounters)
    {
        var (finishRoots, flattened) = RepeatableTaskConditionReader.FlattenAvailableForFinish(rq, _jsonUtil);
        if (flattened.Count == 0)
        {
            return Array.Empty<RepeatableTaskObjectiveDto>();
        }

        var results = new List<RepeatableTaskObjectiveDto>();

        foreach (var obj in flattened)
        {
            foreach (var leaf in obj.Leaves)
            {
                var map = ResolveRepeatableLeafMap(taskId, leaf, rq.Location);

                var requiredItems = leaf.RequiredItems;
                if (requiredItems is { Count: > 0 } && _displayNameResolver is not null)
                {
                    requiredItems = requiredItems
                        .Select(req => req.TargetItemTpls.Count > 0
                            ? req with { TargetItemLabels = _displayNameResolver.ItemNamesOrTpls(req.TargetItemTpls) }
                            : req)
                        .ToArray();
                }

                var raidConstraints = TaskIndexBuilder.LocalizeRaidConstraints(leaf.RaidConstraints, _displayNameResolver);

                var requiredCount = leaf.RequiredCount
                    ?? SumRequiredItemQuantities(requiredItems)
                    ?? RepeatableTaskConditionReader.TryGetCounterCreatorValue(finishRoots, obj.RootConditionId)
                    ?? 0;

                var isCompletedCondition = completedSet is not null
                    && ((!string.IsNullOrWhiteSpace(leaf.ConditionId) && completedSet.Contains(leaf.ConditionId))
                        || (!string.IsNullOrWhiteSpace(obj.RootConditionId) && completedSet.Contains(obj.RootConditionId)));

                ObjectiveProgressState state;
                int currentCount;
                if (taskStatus is TaskStatus.Success or TaskStatus.AvailableForFinish || isCompletedCondition)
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

                    if (requiredCount > 0 && currentCount >= requiredCount && taskStatus != TaskStatus.Locked)
                    {
                        state = ObjectiveProgressState.Complete;
                    }
                    else if (taskStatus == TaskStatus.Started)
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

                results.Add(new RepeatableTaskObjectiveDto(
                    ObjectiveId: $"{taskId}:{leaf.ConditionId}",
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

    private MapRefDto? ResolveRepeatableLeafMap(string taskId, TaskIndexObjectiveLeafDto leaf, string? dbLocation)
    {
        var map = _objectiveMapAssigner is not null
            ? _objectiveMapAssigner.ResolveMap(taskId, leaf, dbLocation)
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

        return TaskIndexBuilder.NormalizeMapRef(map, _mapLocaleResolver);
    }

    private string ResolveRepeatableObjectiveText(
        TaskIndexObjectiveLeafDto leaf,
        string rootConditionId,
        MapRefDto? map,
        int requiredCount,
        IReadOnlyList<TaskItemRequirementDto>? requiredItems)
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
        TaskIndexObjectiveLeafDto leaf,
        MapRefDto? map,
        int requiredCount,
        IReadOnlyList<TaskItemRequirementDto>? requiredItems)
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

    private static string FormatKillTargetLabel(TaskIndexObjectiveLeafDto leaf)
    {
        if (leaf.BotRoles is { Count: > 0 })
        {
            var roles = leaf.BotRoles
                .Where(static r => !string.IsNullOrWhiteSpace(r))
                .Select(TaskIndexBuilder.FormatBotRoleLabel)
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

    private static int? SumRequiredItemQuantities(IReadOnlyList<TaskItemRequirementDto>? requiredItems)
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

    internal static IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> ExtractPmcTasks(object? pmcData)
    {
        var tasks = ProfileValueReader.GetObject(pmcData, "Quests");
        if (tasks is IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> typedList)
        {
            return typedList;
        }

        if (tasks is IEnumerable<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> typedEnumerable)
        {
            return typedEnumerable.ToList();
        }

        if (tasks is not IEnumerable enumerable)
        {
            return Array.Empty<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>();
        }

        var results = new List<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>();
        foreach (var task in enumerable)
        {
            if (task is SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus typedTask)
            {
                results.Add(typedTask);
            }
        }

        return results;
    }

    internal static string ComputeStatusVersion(
        TaskStatusVersionKeys versionKeys,
        string profileId,
        string nickname,
        string side,
        int level,
        IReadOnlyList<TaskStatusTraderInfoDto> traderInfos,
        IReadOnlyDictionary<string, TaskStatus> taskStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByTaskId,
        IReadOnlyDictionary<string, int> taskConditionCounters,
        string indexVersion,
        long experience = 0,
        IReadOnlyDictionary<string, long>? availableAfterUnlockUnixByTaskId = null,
        IReadOnlyList<RepeatableTaskDto>? repeatableTasks = null,
        string? localeCode = null,
        IReadOnlyDictionary<(string TaskId, string ConditionId), TaskLiveProgress>? liveProgress = null)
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

        foreach (var entry in taskStatusById.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var taskId = entry.Key ?? string.Empty;
            if (string.IsNullOrWhiteSpace(taskId)
                || !versionKeys.TaskIds.Contains(taskId)
                || entry.Value == TaskStatus.Locked)
            {
                continue;
            }

            Add("Q|");
            Add(taskId);
            Add("|");

            Add(((int)entry.Value).ToString(CultureInfo.InvariantCulture));
            Add(";");
        }

        foreach (var entry in completedByTaskId.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            var taskId = entry.Key ?? string.Empty;
            if (string.IsNullOrWhiteSpace(taskId)
                || !versionKeys.TaskIds.Contains(taskId)
                || entry.Value.Count == 0)
            {
                continue;
            }

            Add("D|");
            Add(taskId);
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

        if (availableAfterUnlockUnixByTaskId is { Count: > 0 })
        {
            foreach (var entry in availableAfterUnlockUnixByTaskId.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(entry.Key) || !versionKeys.TaskIds.Contains(entry.Key))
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

        if (repeatableTasks is { Count: > 0 })
        {
            foreach (var rq in repeatableTasks
                         .OrderBy(static q => q.Category, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static q => q.TaskId, StringComparer.OrdinalIgnoreCase))
            {
                Add("R|");
                Add(rq.TaskId);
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

        if (liveProgress is { Count: > 0 })
        {
            foreach (var (key, live) in liveProgress.OrderBy(static entry => entry.Key.TaskId, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static entry => entry.Key.ConditionId, StringComparer.OrdinalIgnoreCase))
            {
                if (!taskConditionCounters.ContainsKey(key.ConditionId))
                {
                    canonical.Append(CultureInfo.InvariantCulture,
                        $"LIVE|{key.TaskId}|{key.ConditionId}|{live.Current:R}|{live.Target:R}|{live.IsComplete};");
                }
            }
        }

        return Sha256Hex.Compute(canonical.ToString());
    }

    internal sealed record ProfileTaskProgress(
        string ProfileId,
        string Nickname,
        string Side,
        int Level,
        long Experience,
        IReadOnlyDictionary<string, TaskStatus> TaskStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> CompletedByTaskId,
        IReadOnlyList<TaskStatusTraderInfoDto> TraderInfos,
        IReadOnlyDictionary<string, int> TaskConditionCounters,
        IReadOnlyDictionary<string, long> AvailableAfterUnlockUnixByTaskId,
        IReadOnlyList<RepeatableTaskDto> RepeatableTasks);

    internal sealed class PreparedStatusSnapshot
    {
        internal PreparedStatusSnapshot(
            ProfileTaskProgress progress,
            TaskTreeIndexResponseDto tree,
            TaskStatusVersionResponseDto version,
            IReadOnlyDictionary<(string TaskId, string ConditionId), TaskLiveProgress> liveProgress)
        {
            Progress = progress;
            Tree = tree;
            Version = version;
            LiveProgress = liveProgress;
        }

        internal ProfileTaskProgress Progress { get; }

        internal TaskTreeIndexResponseDto Tree { get; }

        internal TaskStatusVersionResponseDto Version { get; }

        internal IReadOnlyDictionary<(string TaskId, string ConditionId), TaskLiveProgress> LiveProgress { get; }
    }
}

internal sealed class PmcLiveConditionState
{
    private readonly SelectedPmcProfileResult _profile;
    private readonly Dictionary<string, TaskStatusTraderInfoDto> _traders;
    private readonly IReadOnlyDictionary<string, TaskStatus> _tasks;
    private readonly Dictionary<int, int> _hideoutLevels = [];
    private Dictionary<string, double>? _skillLevels;

    internal PmcLiveConditionState(
        SelectedPmcProfileResult profile,
        IReadOnlyList<TaskStatusTraderInfoDto> traders,
        IReadOnlyDictionary<string, TaskStatus> tasks)
    {
        _profile = profile;
        _tasks = tasks;
        _traders = new Dictionary<string, TaskStatusTraderInfoDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in traders)
        {
            _traders.TryAdd(trader.TraderId, trader);
        }

        var hideout = ProfileValueReader.GetObject(profile.PmcData, "Hideout");
        if (ProfileValueReader.GetObject(hideout, "Areas") is IEnumerable areas)
        {
            foreach (var area in areas)
            {
                if (Enum.TryParse<HideoutAreas>(ProfileValueReader.GetString(area, "Type", "AreaType"), true, out var type))
                {
                    _hideoutLevels[(int)type] = ProfileValueReader.GetInt(area, "Level");
                }
            }
        }
    }

    internal TaskLiveProgress? Evaluate(string conditionType, TaskLiveConditionDto condition)
    {
        var type = conditionType.ToUpperInvariant();
        var targetId = condition.TargetId?.Trim();
        if (type == "QUEST" && !string.IsNullOrWhiteSpace(targetId) && condition.TaskStatuses is { Count: > 0 } statuses)
        {
            var complete = targetId.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(taskId => statuses.Contains((int)_tasks.GetValueOrDefault(taskId, TaskStatus.Locked)));
            return new TaskLiveProgress(complete ? 1d : 0d, 1d, complete);
        }

        if (condition.Value is not double target || (type != "LEVEL" && string.IsNullOrWhiteSpace(targetId)))
        {
            return null;
        }

        double? current = type switch
        {
            "LEVEL" => _profile.Profile.Level,
            "SKILL" => (_skillLevels ??= ReadSkillLevels(_profile.PmcData)).GetValueOrDefault(targetId!),
            "TRADERLOYALTY" => _traders.TryGetValue(targetId!, out var trader) ? trader.LoyaltyLevel : 0d,
            "TRADERSTANDING" => _traders.TryGetValue(targetId!, out var trader) ? trader.Standing : 0d,
            "HIDEOUTAREA" when Enum.TryParse<HideoutAreas>(targetId, true, out var area) => _hideoutLevels.GetValueOrDefault((int)area),
            _ => null,
        };
        return current.HasValue ? TaskLiveProgress.Evaluate(current.Value, target, condition.CompareMethod) : null;
    }

    private static Dictionary<string, double> ReadSkillLevels(object? pmc)
    {
        var levels = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var skills = ProfileValueReader.GetObject(pmc, "Skills");
        if (ProfileValueReader.GetObject(skills, "Common") is IEnumerable common)
        {
            foreach (var skill in common)
            {
                var id = ProfileValueReader.GetString(skill, "Id", "Name");
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var xp = ProfileValueReader.TryGetDouble(skill, "Progress");
                var level = xp / SkillProgressMath.XpPerLevel ?? ProfileValueReader.GetDouble(skill, "Level");
                if (double.IsFinite(level))
                {
                    levels[id.Trim()] = Math.Clamp(level, 0d, SkillProgressMath.MaxLevel);
                }
            }
        }

        return levels;
    }
}
