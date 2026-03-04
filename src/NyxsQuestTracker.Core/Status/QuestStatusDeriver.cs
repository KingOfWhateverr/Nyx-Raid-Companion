using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Status;

/// <summary>
/// Derives a simplified quest/objective status snapshot from the quest tree index and profile quest state.
/// </summary>
public sealed class QuestStatusDeriver
{
    /// <summary>
    /// Produces a <see cref="QuestStatusResponseDto"/> for the current quest tree and profile state.
    /// </summary>
    /// <param name="tree">Quest tree index snapshot.</param>
    /// <param name="apiVersion">API contract version string.</param>
    /// <param name="indexVersion">Stable version identifier for the index snapshot.</param>
    /// <param name="statusVersion">Stable version identifier for the status snapshot.</param>
    /// <param name="generatedAtUtc">Timestamp used for <c>generatedAtUtc</c>.</param>
    /// <param name="profileId">Selected profile identifier.</param>
    /// <param name="profileNickname">Selected profile nickname.</param>
    /// <param name="profileSide">Selected profile side string.</param>
    /// <param name="profileLevel">Selected profile level.</param>
    /// <param name="traderInfos">Trader loyalty info for the selected profile.</param>
    /// <param name="questStatusById">Quest status mapping keyed by quest id.</param>
    /// <param name="completedConditionIdsByQuestId">Completed condition ids keyed by quest id.</param>
    /// <param name="taskConditionCounterByConditionId">Best-effort task condition counters keyed by condition id.</param>
    public QuestStatusResponseDto Derive(
        QuestTreeIndexResponseDto tree,
        string apiVersion,
        string indexVersion,
        string statusVersion,
        DateTimeOffset generatedAtUtc,
        string profileId,
        string profileNickname,
        string profileSide,
        int profileLevel,
        IReadOnlyList<QuestStatusTraderInfoDto> traderInfos,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedConditionIdsByQuestId,
        IReadOnlyDictionary<string, int> taskConditionCounterByConditionId)
    {
        if (tree is null) throw new ArgumentNullException(nameof(tree));
        if (apiVersion is null) throw new ArgumentNullException(nameof(apiVersion));
        if (indexVersion is null) throw new ArgumentNullException(nameof(indexVersion));
        if (statusVersion is null) throw new ArgumentNullException(nameof(statusVersion));
        if (profileId is null) throw new ArgumentNullException(nameof(profileId));
        if (profileNickname is null) throw new ArgumentNullException(nameof(profileNickname));
        if (profileSide is null) throw new ArgumentNullException(nameof(profileSide));
        if (traderInfos is null) throw new ArgumentNullException(nameof(traderInfos));
        if (questStatusById is null) throw new ArgumentNullException(nameof(questStatusById));
        if (completedConditionIdsByQuestId is null) throw new ArgumentNullException(nameof(completedConditionIdsByQuestId));
        if (taskConditionCounterByConditionId is null) throw new ArgumentNullException(nameof(taskConditionCounterByConditionId));

        var quests = new List<QuestStatusQuestDto>(tree.Stats.QuestCount);

        var totalObjectives = 0;
        var completeObjectives = 0;
        var inProgressObjectives = 0;
        var unknownObjectives = 0;

        static IEnumerable<QuestConditionNodeDto> FlattenObjectives(IReadOnlyList<QuestConditionNodeDto>? roots)
        {
            if (roots is null || roots.Count == 0)
            {
                yield break;
            }

            // Pre-order traversal (parent -> children) with deterministic sibling order already applied upstream.
            var stack = new Stack<QuestConditionNodeDto>();
            for (var i = roots.Count - 1; i >= 0; i--)
            {
                stack.Push(roots[i]);
            }

            while (stack.Count > 0)
            {
                var n = stack.Pop();
                yield return n;

                if (n.Children is null || n.Children.Count == 0)
                {
                    continue;
                }

                for (var i = n.Children.Count - 1; i >= 0; i--)
                {
                    stack.Push(n.Children[i]);
                }
            }
        }

        foreach (var trader in tree.Traders ?? Array.Empty<QuestTreeTraderDto>())
        {
            foreach (var quest in trader.Quests ?? Array.Empty<QuestBranchDto>())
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

                var tmpObjectives = new List<TempObjective>(quest.Objectives?.Count ?? 0);

                foreach (var obj in FlattenObjectives(quest.Objectives))
                {
                    totalObjectives++;

                    var objectiveId = obj.ObjectiveId ?? string.Empty;
                    var conditionId = obj.ConditionId ?? string.Empty;

                    var state = DeriveObjectiveState(status, conditionId, completedSet);

                    QuestStatusObjectiveProgressDto? progress = null;
                    QuestStatusObjectiveQuantityDto? quantity = null;

                    var required = ResolveRequiredCount(obj);
                    if (required > 0)
                    {
                        var current = taskConditionCounterByConditionId.TryGetValue(conditionId, out var c) ? c : 0;
                        if (current < 0) current = 0;
                        if (current > required) current = required;

                        // Treat satisfied counters as complete even if the quest does not persist
                        // the condition id in completedConditions.
                        if (state != ObjectiveProgressState.Unknown && current >= required)
                        {
                            state = ObjectiveProgressState.Complete;
                        }

                        // Completed objectives should display as total/total in the UI.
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

                // Pair FindItem conditions to their related hand-in objectives so we can avoid inventory scanning.
                // Prefer explicit numbering relationships (e.g., 1 -> 1.1), then fall back to nearest preceding FindItem.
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

                quests.Add(new QuestStatusQuestDto(
                    QuestId: questId,
                    Status: status,
                    CompletedConditionIds: completed,
                    Objectives: objectiveDtos));
            }
        }

        var stats = new QuestStatusStatsDto(
            QuestCount: quests.Count,
            ObjectiveCount: totalObjectives,
            CompleteObjectiveCount: completeObjectives,
            InProgressObjectiveCount: inProgressObjectives,
            UnknownObjectiveCount: unknownObjectives);

        return new QuestStatusResponseDto(
            ApiVersion: apiVersion,
            IndexVersion: indexVersion,
            StatusVersion: statusVersion,
            GeneratedAtUtc: generatedAtUtc.UtcDateTime.ToString("O"),
            Stats: stats,
            Profile: new QuestStatusProfileDto(
                ProfileId: profileId,
                Nickname: profileNickname,
                Side: profileSide,
                Level: profileLevel),
            Traders: traderInfos,
            Quests: quests);
    }

    private static int ResolveRequiredCount(QuestConditionNodeDto objective)
    {
        if (objective.RequiredCount is > 0)
        {
            return objective.RequiredCount.Value;
        }

        if (objective.RequiredItems is null || objective.RequiredItems.Count == 0)
        {
            return 0;
        }

        var required = 0;
        foreach (var req in objective.RequiredItems)
        {
            if (req is null || req.Quantity <= 0)
            {
                continue;
            }

            required += req.Quantity;
        }

        return required;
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

        // Keep this tolerant: the quest DB / docs are inconsistent across versions.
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
            if (!string.IsNullOrWhiteSpace(id) && !byObjectiveId.ContainsKey(id))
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

            // Preferred: 1 -> 1.1 style numbering.
            var handId = hand.ObjectiveId;
            if (!string.IsNullOrWhiteSpace(handId))
            {
                var dot = handId.LastIndexOf(".", StringComparison.Ordinal);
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

            // Fallback: nearest preceding unpaired FindItem.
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

            // Mirror the hand-in state onto the FindItem objective.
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
