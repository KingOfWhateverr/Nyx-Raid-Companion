using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Core.Status;

public sealed class QuestStatusDeriver
{
    public static QuestStatusResponseDto Derive(
        QuestStatusProjection projection,
        string apiVersion,
        string statusVersion,
        DateTimeOffset generatedAtUtc,
        string profileId,
        string profileNickname,
        string profileSide,
        int profileLevel,
        IReadOnlyList<QuestStatusTraderInfoDto> traderInfos,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedConditionIdsByQuestId,
        IReadOnlyDictionary<string, int> taskConditionCounterByConditionId,
        long profileExperience = 0,
        IReadOnlyDictionary<string, long>? availableAfterUnlockUnixByQuestId = null,
        IReadOnlyList<RepeatableQuestDto>? repeatableQuests = null)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(apiVersion);
        ArgumentNullException.ThrowIfNull(statusVersion);
        ArgumentNullException.ThrowIfNull(profileId);
        ArgumentNullException.ThrowIfNull(profileNickname);
        ArgumentNullException.ThrowIfNull(profileSide);
        ArgumentNullException.ThrowIfNull(traderInfos);
        ArgumentNullException.ThrowIfNull(questStatusById);
        ArgumentNullException.ThrowIfNull(completedConditionIdsByQuestId);
        ArgumentNullException.ThrowIfNull(taskConditionCounterByConditionId);

        var quests = new List<QuestStatusQuestDto>(projection.QuestCount);

        var totalObjectives = 0;
        var completeObjectives = 0;
        var inProgressObjectives = 0;
        var unknownObjectives = 0;

        foreach (var quest in projection.Quests)
        {
            var questId = quest.QuestId ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            var status = questStatusById.TryGetValue(questId, out var s) ? s : QuestStatus.Locked;

            var completed = completedConditionIdsByQuestId.TryGetValue(questId, out var cc)
                ? cc.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            var completedSet = completed.Count == 0
                ? null
                : new HashSet<string>(completed, StringComparer.OrdinalIgnoreCase);

            var tmpObjectives = new List<TempObjective>(quest.Objectives.Count);

            foreach (var obj in quest.Objectives)
            {
                totalObjectives++;

                var objectiveId = obj.ObjectiveId ?? string.Empty;
                var conditionId = obj.ConditionId ?? string.Empty;

                var state = DeriveObjectiveState(status, conditionId, completedSet);

                QuestStatusObjectiveProgressDto? progress = null;
                QuestStatusObjectiveQuantityDto? quantity = null;

                var required = obj.RequiredCount;
                if (required > 0)
                {
                    var current = taskConditionCounterByConditionId.TryGetValue(conditionId, out var c) ? c : 0;
                    if (current < 0) current = 0;
                    if (current > required) current = required;

                    if (state != ObjectiveProgressState.Unknown && current >= required)
                    {
                        state = ObjectiveProgressState.Complete;
                    }

                    if (state == ObjectiveProgressState.Complete)
                    {
                        current = required;
                    }

                    var percent = (int)Math.Floor(((double)current / required) * 100.0);
                    if (percent < 0) percent = 0;
                    if (percent > 100) percent = 100;

                    progress = new QuestStatusObjectiveProgressDto(
                        Current: current,
                        Required: required,
                        Percent: percent);

                    quantity = new QuestStatusObjectiveQuantityDto(
                        Current: current,
                        Required: required);
                }

                tmpObjectives.Add(new TempObjective(
                    ObjectiveId: objectiveId,
                    ConditionId: conditionId,
                    QuestType: obj.QuestType,
                    State: state,
                    Progress: progress,
                    Quantity: quantity));
            }

            ApplyFindItemStateOverrides(tmpObjectives);

            var objectiveDtos = new List<QuestStatusObjectiveDto>(tmpObjectives.Count);
            foreach (var t in tmpObjectives)
            {
                switch (t.State)
                {
                    case ObjectiveProgressState.Complete:
                        completeObjectives++;
                        break;
                    case ObjectiveProgressState.InProgress:
                        inProgressObjectives++;
                        break;
                    default:
                        unknownObjectives++;
                        break;
                }

                objectiveDtos.Add(new QuestStatusObjectiveDto(
                    ObjectiveId: t.ObjectiveId,
                    ConditionId: t.ConditionId,
                    State: t.State,
                    Progress: t.Progress,
                    Quantity: t.Quantity));
            }

            long? availableAfterUnlockUnix = null;
            if (status == QuestStatus.AvailableAfter
                && availableAfterUnlockUnixByQuestId is not null
                && availableAfterUnlockUnixByQuestId.TryGetValue(questId, out var unlockUnix)
                && unlockUnix > 0)
            {
                availableAfterUnlockUnix = unlockUnix;
            }

            quests.Add(new QuestStatusQuestDto(
                QuestId: questId,
                Status: status,
                CompletedConditionIds: completed,
                Objectives: objectiveDtos,
                AvailableAfterUnlockUnix: availableAfterUnlockUnix));
        }

        var stats = new QuestStatusStatsDto(
            QuestCount: quests.Count,
            ObjectiveCount: totalObjectives,
            CompleteObjectiveCount: completeObjectives,
            InProgressObjectiveCount: inProgressObjectives,
            UnknownObjectiveCount: unknownObjectives);

        return new QuestStatusResponseDto(
            ApiVersion: apiVersion,
            IndexVersion: projection.IndexVersion,
            StatusVersion: statusVersion,
            GeneratedAtUtc: generatedAtUtc.UtcDateTime.ToString("O"),
            Stats: stats,
            Profile: new QuestStatusProfileDto(
                ProfileId: profileId,
                Nickname: profileNickname,
                Side: profileSide,
                Level: profileLevel,
                Experience: profileExperience),
            Traders: traderInfos,
            Quests: quests,
            RepeatableQuests: repeatableQuests);
    }

    private static ObjectiveProgressState DeriveObjectiveState(
        QuestStatus questStatus,
        string conditionId,
        HashSet<string>? completedConditionIds)
    {
        if (questStatus is QuestStatus.Success or QuestStatus.AvailableForFinish)
        {
            return ObjectiveProgressState.Complete;
        }

        if (!string.IsNullOrWhiteSpace(conditionId) && completedConditionIds is not null && completedConditionIds.Contains(conditionId))
        {
            return ObjectiveProgressState.Complete;
        }

        if (questStatus == QuestStatus.Started)
        {
            return ObjectiveProgressState.InProgress;
        }

        return ObjectiveProgressState.Unknown;
    }

    private static bool IsHandInObjective(string? questType)
    {
        if (string.IsNullOrWhiteSpace(questType))
        {
            return false;
        }

        return questType.Equals("HandoverItem", StringComparison.OrdinalIgnoreCase)
               || questType.Equals("ItemHandover", StringComparison.OrdinalIgnoreCase)
               || questType.Equals("ItemDelivery", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFindObjective(string? questType)
    {
        if (string.IsNullOrWhiteSpace(questType))
        {
            return false;
        }

        return questType.Equals("FindItem", StringComparison.OrdinalIgnoreCase);
    }

    private static void ApplyFindItemStateOverrides(List<TempObjective> objectives)
    {
        if (objectives.Count == 0)
        {
            return;
        }

        var byObjectiveId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < objectives.Count; i++)
        {
            var id = objectives[i].ObjectiveId;
            if (!string.IsNullOrWhiteSpace(id) && !byObjectiveId.TryGetValue(id, out _))
            {
                byObjectiveId.Add(id, i);
            }
        }

        var pairedFindIndexes = new HashSet<int>();

        for (var handIndex = 0; handIndex < objectives.Count; handIndex++)
        {
            var hand = objectives[handIndex];
            if (!IsHandInObjective(hand.QuestType))
            {
                continue;
            }

            int? findIndex = null;

            var handId = hand.ObjectiveId;
            if (!string.IsNullOrWhiteSpace(handId))
            {
                var dot = handId.LastIndexOf('.');
                if (dot > 0)
                {
                    var parentId = handId.Substring(0, dot);
                    if (byObjectiveId.TryGetValue(parentId, out var parentIndex))
                    {
                        if (IsFindObjective(objectives[parentIndex].QuestType))
                        {
                            findIndex = parentIndex;
                        }
                    }
                }
            }

            if (findIndex is null)
            {
                for (var j = handIndex - 1; j >= 0; j--)
                {
                    if (!IsFindObjective(objectives[j].QuestType))
                    {
                        continue;
                    }

                    if (pairedFindIndexes.Contains(j))
                    {
                        continue;
                    }

                    findIndex = j;
                    break;
                }
            }

            if (findIndex is null)
            {
                continue;
            }

            var fi = findIndex.Value;
            pairedFindIndexes.Add(fi);

            var find = objectives[fi];
            objectives[fi] = find with
            {
                State = hand.State,
                Progress = null
            };
        }
    }

    private sealed record TempObjective(
        string ObjectiveId,
        string ConditionId,
        string? QuestType,
        ObjectiveProgressState State,
        QuestStatusObjectiveProgressDto? Progress,
        QuestStatusObjectiveQuantityDto? Quantity);
}
