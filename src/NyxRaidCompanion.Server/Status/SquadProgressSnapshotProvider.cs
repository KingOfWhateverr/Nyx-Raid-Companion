using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Status;

// Projects compact, cache-backed task & key progress snapshots for up to 5 co-op squadmates.
[Injectable(InjectionType.Scoped)]
public sealed class SquadProgressSnapshotProvider
{
    public const int MaxSquadMembers = 5;

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly TaskIndexProvider _taskIndexProvider;
    private readonly ProfileTaskStatusSnapshotProvider _statusProvider;
    private readonly ProfileRequiredItemInventorySnapshotProvider _itemsProvider;
    private readonly SaveServer? _saveServer;
    private readonly FikaMatchBridge? _fikaMatchBridge;
    private readonly ActiveRaidStateResolver? _raidStateResolver;

    public SquadProgressSnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        TaskIndexProvider taskIndexProvider,
        ProfileTaskStatusSnapshotProvider statusProvider,
        ProfileRequiredItemInventorySnapshotProvider itemsProvider,
        SaveServer? saveServer = null,
        FikaMatchBridge? fikaMatchBridge = null,
        ActiveRaidStateResolver? raidStateResolver = null)
    {
        _profileResolver = profileResolver;
        _taskIndexProvider = taskIndexProvider;
        _statusProvider = statusProvider;
        _itemsProvider = itemsProvider;
        _saveServer = saveServer;
        _fikaMatchBridge = fikaMatchBridge;
        _raidStateResolver = raidStateResolver;
    }

    public static IReadOnlyList<string> ParseProfileIds(string? raw, string? excludeProfileId = null)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var result = new List<string>(MaxSquadMembers);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(excludeProfileId))
        {
            seen.Add(excludeProfileId.Trim());
        }

        foreach (var segment in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrWhiteSpace(segment) || !seen.Add(segment))
            {
                continue;
            }

            result.Add(segment);
            if (result.Count >= MaxSquadMembers)
            {
                break;
            }
        }

        return result;
    }

    public string BuildVersion(
        IReadOnlyList<string> requestedProfileIds,
        bool includeAvailable = false,
        FikaRaidSquadDto? selfFikaRaid = null)
    {
        var normalized = NormalizeRequestedIds(requestedProfileIds);
        if (normalized.Count == 0)
        {
            return string.Empty;
        }

        var allProfiles = _saveServer?.GetProfiles();
        var presences = _fikaMatchBridge?.GetAllPresences();
        var mateStatusById = BuildMatchMemberLookup(selfFikaRaid);
        var hashInput = new StringBuilder();
        hashInput.Append(includeAvailable ? "1|" : "0|");
        var resolvedCount = 0;

        foreach (var profileId in normalized)
        {
            if (!TryResolveHumanMember(profileId, allProfiles, out var resolved))
            {
                continue;
            }

            var treeOutcome = _taskIndexProvider.TryResolveTreeForRequest(resolved, out var tree);
            if (treeOutcome != ColdIndexOutcome.Ready || tree is null)
            {
                continue;
            }

            resolvedCount++;
            var statusVer = _statusProvider.BuildStatusVersion(resolved, tree).StatusVersion;
            var itemsVer = _itemsProvider.BuildVersion(resolved, tree).ItemsVersion;
            var (presence, inRaidLoc, isDead, isTransiting, isSpectator) =
                ReadLiveMemberState(resolved.ProfileId, resolved.Profile.Nickname, presences, mateStatusById);

            hashInput
                .Append(resolved.ProfileId).Append(':')
                .Append(tree.IndexVersion).Append(':')
                .Append(statusVer).Append(':')
                .Append(itemsVer).Append(':')
                .Append(presence ?? "").Append(':')
                .Append(inRaidLoc ?? "").Append(':')
                .Append(isDead ? '1' : '0')
                .Append(isTransiting ? '1' : '0')
                .Append(isSpectator ? '1' : '0')
                .Append('|');
        }

        return resolvedCount > 0 ? Sha256Hex.Compute(hashInput.ToString()) : string.Empty;
    }

    public SquadProgressResponseDto Build(
        IReadOnlyList<string> requestedProfileIds,
        bool includeAvailable = false,
        FikaRaidSquadDto? selfFikaRaid = null)
    {
        var normalized = NormalizeRequestedIds(requestedProfileIds);
        var allProfiles = _saveServer?.GetProfiles();
        var presences = _fikaMatchBridge?.GetAllPresences();
        var mateStatusById = BuildMatchMemberLookup(selfFikaRaid);
        var members = new List<SquadMemberProgressDto>(normalized.Count);
        var hashInput = new StringBuilder();
        hashInput.Append(includeAvailable ? "1|" : "0|");

        foreach (var profileId in normalized)
        {
            if (!TryResolveHumanMember(profileId, allProfiles, out var resolved))
            {
                continue;
            }

            var treeOutcome = _taskIndexProvider.TryResolveTreeForRequest(resolved, out var tree);
            if (treeOutcome != ColdIndexOutcome.Ready || tree is null)
            {
                continue;
            }

            var preparedStatus = _statusProvider.PrepareStatusSnapshot(resolved, tree);
            var statusVersion = ProfileTaskStatusSnapshotProvider.BuildStatusVersion(preparedStatus).StatusVersion;
            var statusDto = _statusProvider.BuildStatusSnapshot(preparedStatus);

            var preparedItems = _itemsProvider.PrepareSnapshot(resolved, tree);
            var itemsVersion = ProfileRequiredItemInventorySnapshotProvider.BuildVersion(preparedItems).ItemsVersion;
            var itemsDto = ProfileRequiredItemInventorySnapshotProvider.Build(preparedItems);

            var (presence, inRaidLoc, isDead, isTransiting, isSpectator) =
                ReadLiveMemberState(resolved.ProfileId, statusDto.Profile.Nickname, presences, mateStatusById);

            hashInput
                .Append(resolved.ProfileId).Append(':')
                .Append(tree.IndexVersion).Append(':')
                .Append(statusVersion).Append(':')
                .Append(itemsVersion).Append(':')
                .Append(presence ?? "").Append(':')
                .Append(inRaidLoc ?? "").Append(':')
                .Append(isDead ? '1' : '0')
                .Append(isTransiting ? '1' : '0')
                .Append(isSpectator ? '1' : '0')
                .Append('|');

            var tasks = ProjectMemberTasks(tree, statusDto, itemsDto, includeAvailable);
            var ownedKeys = itemsDto.OwnedKeys ?? [];

            members.Add(new SquadMemberProgressDto(
                ProfileId: resolved.ProfileId,
                Nickname: string.IsNullOrWhiteSpace(statusDto.Profile.Nickname) ? resolved.ProfileId : statusDto.Profile.Nickname,
                Side: statusDto.Profile.Side,
                Level: statusDto.Profile.Level,
                FikaPresence: presence,
                InRaidLocation: inRaidLoc,
                IsDead: isDead,
                IsTransiting: isTransiting,
                IsSpectator: isSpectator,
                ActiveTasks: tasks,
                OwnedKeys: ownedKeys));
        }

        var squadVersion = members.Count > 0 ? Sha256Hex.Compute(hashInput.ToString()) : string.Empty;
        return new SquadProgressResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            SquadVersion: squadVersion,
            GeneratedAtUtc: DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            Members: members);
    }

    private bool TryResolveHumanMember(
        string requestedProfileId,
        IReadOnlyDictionary<MongoId, SptProfile>? allProfiles,
        out SelectedPmcProfileResult resolved)
    {
        resolved = default!;
        if (string.IsNullOrWhiteSpace(requestedProfileId))
        {
            return false;
        }

        if (allProfiles is not null
            && MongoId.IsValidMongoId(requestedProfileId)
            && allProfiles.TryGetValue(new MongoId(requestedProfileId.ToLowerInvariant()), out var rawProfile)
            && LiveProfileSnapshotRetry.IsHeadlessProfile(rawProfile))
        {
            return false;
        }

        var candidate = _profileResolver.Resolve(requestedProfileId);
        if (string.IsNullOrWhiteSpace(candidate.ProfileId)
            || !string.Equals(candidate.ProfileId, requestedProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (allProfiles is not null
            && MongoId.IsValidMongoId(candidate.ProfileId)
            && allProfiles.TryGetValue(new MongoId(candidate.ProfileId.ToLowerInvariant()), out var resolvedRaw)
            && LiveProfileSnapshotRetry.IsHeadlessProfile(resolvedRaw))
        {
            return false;
        }

        resolved = new SelectedPmcProfileResult(candidate);
        return true;
    }

    private (string? Presence, string? InRaidLocation, bool IsDead, bool IsTransiting, bool IsSpectator) ReadLiveMemberState(
        string profileId,
        string? nickname,
        IReadOnlyDictionary<string, FikaPlayerPresenceSnapshot>? presences,
        Dictionary<string, FikaSquadmateDto> mateStatusById)
    {
        string? presence = null;
        string? inRaidLocation = null;
        if (presences is not null)
        {
            FikaPlayerPresenceSnapshot? snap = null;
            if (presences.TryGetValue(profileId, out var byId))
            {
                snap = byId;
            }
            else if (!string.IsNullOrWhiteSpace(nickname) && presences.TryGetValue(nickname, out var byNick))
            {
                snap = byNick;
            }

            if (snap is not null)
            {
                presence = snap.Activity;
                if (string.Equals(snap.Activity, "in_raid", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(snap.RaidLocation)
                    && !string.Equals(snap.RaidLocation, "none", StringComparison.OrdinalIgnoreCase))
                {
                    inRaidLocation = RaidBoardUiMetadataHelper.NormalizeMapBucketId(snap.RaidLocation) ?? snap.RaidLocation;
                }
            }
        }

        if (_raidStateResolver is not null)
        {
            var raid = _raidStateResolver.Resolve(profileId);
            if (raid.InRaid && !string.IsNullOrWhiteSpace(raid.Location))
            {
                inRaidLocation = raid.Location;
                presence = "in_raid";
            }
        }

        var isDead = false;
        var isTransiting = false;
        var isSpectator = false;
        if (mateStatusById.TryGetValue(profileId, out var mate))
        {
            isDead = mate.IsDead;
            isTransiting = mate.IsTransiting;
            isSpectator = mate.IsSpectator;
        }

        return (presence, inRaidLocation, isDead, isTransiting, isSpectator);
    }

    private static IReadOnlyList<SquadMemberTaskDto> ProjectMemberTasks(
        TaskTreeIndexResponseDto tree,
        TaskStatusResponseDto statusDto,
        RequiredItemInventoryResponseDto itemsDto,
        bool includeAvailable)
    {
        var statusByTaskId = new Dictionary<string, TaskStatusTaskDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var taskStatus in statusDto.Tasks)
        {
            if (!string.IsNullOrWhiteSpace(taskStatus.TaskId))
            {
                statusByTaskId[taskStatus.TaskId] = taskStatus;
            }
        }

        // Working FiR stash pool decremented across active tasks so 1 FiR item in stash is not double-credited.
        var remainingFirStashByTpl = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var stack in itemsDto.Items ?? [])
        {
            if (!stack.FoundInRaid || stack.Count <= 0 || string.IsNullOrWhiteSpace(stack.TemplateId))
            {
                continue;
            }

            var tpl = stack.TemplateId.Trim();
            remainingFirStashByTpl[tpl] = remainingFirStashByTpl.TryGetValue(tpl, out var existing) ? existing + stack.Count : stack.Count;
        }

        var result = new List<SquadMemberTaskDto>();
        foreach (var trader in tree.Traders ?? [])
        {
            foreach (var task in trader.Tasks ?? [])
            {
                if (!statusByTaskId.TryGetValue(task.TaskId, out var liveTask))
                {
                    continue;
                }

                var isActive = liveTask.Status == TaskStatus.Started || liveTask.Status == TaskStatus.AvailableForFinish;
                var isIncluded = isActive || (includeAvailable && liveTask.Status == TaskStatus.AvailableForStart);
                if (!isIncluded)
                {
                    continue;
                }

                var isTurnInReady = liveTask.Status == TaskStatus.AvailableForFinish;
                var objectiveStatusById = new Dictionary<string, TaskStatusObjectiveDto>(StringComparer.OrdinalIgnoreCase);
                foreach (var obj in liveTask.Objectives)
                {
                    if (!string.IsNullOrWhiteSpace(obj.ConditionId))
                    {
                        objectiveStatusById[obj.ConditionId] = obj;
                    }
                    else if (!string.IsNullOrWhiteSpace(obj.ObjectiveId))
                    {
                        objectiveStatusById[obj.ObjectiveId] = obj;
                    }
                }

                var completedConditionIds = new HashSet<string>(liveTask.CompletedConditionIds ?? [], StringComparer.OrdinalIgnoreCase);
                var taskMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var remainingObjectives = new List<SquadMemberObjectiveDto>();
                var pendingFirCandidates = new List<(IReadOnlyList<string> Tpls, string Label, int StillNeeded, bool IsHandover)>();

                var allObjectives = new List<TaskConditionNodeDto>();
                CollectAllObjectives(task.Objectives, allObjectives);

                if (!isTurnInReady)
                {
                    foreach (var node in allObjectives)
                    {
                        var conditionId = !string.IsNullOrWhiteSpace(node.ConditionId) ? node.ConditionId : node.ObjectiveId;
                        objectiveStatusById.TryGetValue(conditionId, out var objStatus);
                        var isComplete = completedConditionIds.Contains(conditionId)
                            || objStatus?.State == ObjectiveProgressState.Complete;
                        if (isComplete)
                        {
                            continue;
                        }

                        var objMaps = ExtractNormalizedMapIds(node.Map);
                        foreach (var mapId in objMaps)
                        {
                            taskMapIds.Add(mapId);
                        }

                        var required = objStatus?.Progress?.Required
                            ?? (double?)objStatus?.Quantity?.Required
                            ?? node.RequiredCount
                            ?? 1;
                        var current = objStatus?.Progress?.Current
                            ?? (double?)objStatus?.Quantity?.Current
                            ?? 0;

                        remainingObjectives.Add(new SquadMemberObjectiveDto(
                            ConditionId: conditionId,
                            ObjectiveText: string.IsNullOrWhiteSpace(node.ConditionText) ? (task.Title ?? task.TaskName) : node.ConditionText,
                            MapIds: objMaps,
                            CurrentProgress: current,
                            RequiredCount: required,
                            IsComplete: false));

                        if (isActive && node.RequiredItems is { Count: > 0 })
                        {
                            var isHandover = IsHandoverObjectiveType(node.TaskType);
                            foreach (var req in node.RequiredItems)
                            {
                                if (!req.FoundInRaid || req.IsTaskItem == true || req.TargetItemTpls is not { Count: > 0 })
                                {
                                    continue;
                                }

                                var cleanedTpls = req.TargetItemTpls
                                    .Where(static t => !string.IsNullOrWhiteSpace(t))
                                    .Select(static t => t.Trim())
                                    .Distinct(StringComparer.OrdinalIgnoreCase)
                                    .OrderBy(static t => t, StringComparer.OrdinalIgnoreCase)
                                    .ToList();
                                if (cleanedTpls.Count == 0)
                                {
                                    continue;
                                }

                                var handedIn = (int)Math.Floor(Math.Max(0, current));
                                var stillNeeded = Math.Max(0, req.Quantity - handedIn);
                                if (stillNeeded <= 0)
                                {
                                    continue;
                                }

                                var label = req.TargetItemLabels is { Count: > 0 } && !string.IsNullOrWhiteSpace(req.TargetItemLabels[0])
                                    ? string.Join(" / ", req.TargetItemLabels.Where(static l => !string.IsNullOrWhiteSpace(l)))
                                    : cleanedTpls[0];
                                pendingFirCandidates.Add((cleanedTpls, label, stillNeeded, isHandover));
                            }
                        }
                    }
                }

                // Deduplicate paired FindItem + HandoverItem within the same task (HandoverItem reflects partial hand-ins accurately).
                var dedupedTaskFir = new Dictionary<string, (IReadOnlyList<string> Tpls, string Label, int StillNeeded, bool IsHandover)>(StringComparer.OrdinalIgnoreCase);
                foreach (var cand in pendingFirCandidates)
                {
                    var sig = string.Join(",", cand.Tpls);
                    if (!dedupedTaskFir.TryGetValue(sig, out var prev))
                    {
                        dedupedTaskFir[sig] = cand;
                    }
                    else if (cand.IsHandover && !prev.IsHandover)
                    {
                        dedupedTaskFir[sig] = cand;
                    }
                    else if (cand.IsHandover == prev.IsHandover && cand.StillNeeded > prev.StillNeeded)
                    {
                        dedupedTaskFir[sig] = cand;
                    }
                }

                var neededFirItems = new List<SquadMemberNeededItemDto>();
                foreach (var (_, cand) in dedupedTaskFir)
                {
                    long availableInStash = 0;
                    foreach (var tpl in cand.Tpls)
                    {
                        if (remainingFirStashByTpl.TryGetValue(tpl, out var count))
                        {
                            availableInStash += count;
                        }
                    }

                    var consumed = Math.Min(cand.StillNeeded, availableInStash);
                    var remainingToDeduct = consumed;
                    if (remainingToDeduct > 0)
                    {
                        foreach (var tpl in cand.Tpls)
                        {
                            if (!remainingFirStashByTpl.TryGetValue(tpl, out var count) || count <= 0)
                            {
                                continue;
                            }

                            var take = Math.Min(count, remainingToDeduct);
                            remainingFirStashByTpl[tpl] = count - take;
                            remainingToDeduct -= take;
                            if (remainingToDeduct <= 0)
                            {
                                break;
                            }
                        }
                    }

                    var shortage = (int)Math.Max(0, cand.StillNeeded - consumed);
                    if (shortage > 0)
                    {
                        foreach (var tpl in cand.Tpls)
                        {
                            neededFirItems.Add(new SquadMemberNeededItemDto(tpl, cand.Label, shortage));
                        }
                    }
                }

                var requiredKeyTpls = new List<string>();
                List<TaskKeyRequirementDto>? requiredKeys = null;
                if (!isTurnInReady && task.RequiredKeys is { Count: > 0 })
                {
                    var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var key in task.RequiredKeys)
                    {
                        if (key.Optional || string.IsNullOrWhiteSpace(key.TemplateId))
                        {
                            continue;
                        }

                        var normalizedKeyMap = !string.IsNullOrWhiteSpace(key.MapId)
                            ? (RaidBoardUiMetadataHelper.NormalizeMapBucketId(key.MapId) ?? key.MapId.Trim())
                            : string.Empty;
                        if (!string.IsNullOrWhiteSpace(normalizedKeyMap)
                            && taskMapIds.Count > 0
                            && !taskMapIds.Contains(normalizedKeyMap))
                        {
                            continue;
                        }

                        var trimmedTpl = key.TemplateId.Trim();
                        if (seenKeys.Add($"{trimmedTpl}|{normalizedKeyMap}"))
                        {
                            if (!requiredKeyTpls.Contains(trimmedTpl, StringComparer.OrdinalIgnoreCase))
                            {
                                requiredKeyTpls.Add(trimmedTpl);
                            }

                            requiredKeys ??= [];
                            requiredKeys.Add(key with { TemplateId = trimmedTpl, MapId = normalizedKeyMap });
                        }
                    }
                }

                result.Add(new SquadMemberTaskDto(
                    TaskId: task.TaskId,
                    Title: string.IsNullOrWhiteSpace(task.Title) ? task.TaskName : task.Title,
                    TraderId: task.TraderId,
                    Status: liveTask.Status,
                    MapIds: taskMapIds.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase).ToList(),
                    RemainingObjectives: remainingObjectives,
                    RequiredKeyTpls: requiredKeyTpls,
                    NeededFirItems: neededFirItems,
                    RequiredKeys: requiredKeys));
            }
        }

        return result;
    }

    private static bool IsHandoverObjectiveType(string? taskType)
    {
        if (string.IsNullOrWhiteSpace(taskType))
        {
            return false;
        }

        var normalized = taskType.Trim();
        return string.Equals(normalized, "HandoverItem", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "ItemHandover", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "ItemDelivery", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalized, "GiveItem", StringComparison.OrdinalIgnoreCase);
    }

    private static void CollectAllObjectives(
        IReadOnlyList<TaskConditionNodeDto>? nodes,
        List<TaskConditionNodeDto> target)
    {
        if (nodes is null || nodes.Count == 0)
        {
            return;
        }

        foreach (var node in nodes)
        {
            target.Add(node);
            if (node.Children is { Count: > 0 })
            {
                CollectAllObjectives(node.Children, target);
            }
        }
    }

    private static List<string> ExtractNormalizedMapIds(MapRefDto? map)
    {
        var ids = new List<string>();
        if (map is null)
        {
            return ids;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (map.Ids is { Count: > 0 })
        {
            foreach (var raw in map.Ids)
            {
                var norm = RaidBoardUiMetadataHelper.NormalizeMapBucketId(raw);
                if (!string.IsNullOrWhiteSpace(norm) && !IsSyntheticMap(norm) && seen.Add(norm))
                {
                    ids.Add(norm);
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(map.Id))
        {
            var norm = RaidBoardUiMetadataHelper.NormalizeMapBucketId(map.Id);
            if (!string.IsNullOrWhiteSpace(norm) && !IsSyntheticMap(norm) && seen.Add(norm))
            {
                ids.Add(norm);
            }
        }

        return ids;
    }

    private static bool IsSyntheticMap(string mapId)
        => string.Equals(mapId, "any", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "any_location", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "unknown", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "multiple", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "unresolved", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "hand_in", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "skill_progress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "__task__", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "loyalty_progress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "gunsmith_progress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "sell_progress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "equipment_progress", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "hideout", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "arena", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mapId, "no_map", StringComparison.OrdinalIgnoreCase);

    private static List<string> NormalizeRequestedIds(IReadOnlyList<string>? rawIds)
    {
        var result = new List<string>(MaxSquadMembers);
        if (rawIds is null || rawIds.Count == 0)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
                if (result.Count >= MaxSquadMembers)
                {
                    break;
                }
            }
        }

        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private static Dictionary<string, FikaSquadmateDto> BuildMatchMemberLookup(FikaRaidSquadDto? fikaRaid)
    {
        var map = new Dictionary<string, FikaSquadmateDto>(StringComparer.OrdinalIgnoreCase);
        if (fikaRaid?.Squadmates is null)
        {
            return map;
        }

        foreach (var mate in fikaRaid.Squadmates)
        {
            if (!string.IsNullOrWhiteSpace(mate.ProfileId))
            {
                map[mate.ProfileId] = mate;
            }
        }

        return map;
    }
}
