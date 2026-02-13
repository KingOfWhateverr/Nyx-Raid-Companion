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

                var objectiveDtos = new List<QuestStatusObjectiveDto>(quest.Objectives?.Count ?? 0);

                foreach (var obj in FlattenObjectives(quest.Objectives))
                {
                    totalObjectives++;

                    var objectiveId = obj.ObjectiveId ?? string.Empty;
                    var conditionId = obj.ConditionId ?? string.Empty;

                    var state = DeriveObjectiveState(status, conditionId, completedSet);

                    switch (state)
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

                                        QuestStatusObjectiveProgressDto? progress = null;

                    if (IsHandInObjective(obj.QuestType))
                    {
                        var required = 0;
                        if (obj.RequiredItems is not null && obj.RequiredItems.Count > 0)
                        {
                            foreach (var req in obj.RequiredItems)
                            {
                                if (req is null) continue;
                                if (req.Quantity > 0) required += req.Quantity;
                            }
                        }

                        if (required > 0)
                        {
                            var current = taskConditionCounterByConditionId.TryGetValue(conditionId, out var c) ? c : 0;
                            if (current < 0) current = 0;
                            if (current > required) current = required;

                            var percent = (int)Math.Floor(((double)current / required) * 100.0);
                            if (percent < 0) percent = 0;
                            if (percent > 100) percent = 100;

                            progress = new QuestStatusObjectiveProgressDto(
                                Current: current,
                                Required: required,
                                Percent: percent);
                        }
                    }

                    objectiveDtos.Add(new QuestStatusObjectiveDto(
                        ObjectiveId: objectiveId,
                        ConditionId: conditionId,
                        State: state,
                        Progress: progress));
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

    private static ObjectiveProgressState DeriveObjectiveState(
        QuestStatus questStatus,
        string conditionId,
        HashSet<string>? completedConditionIds)
    {
        if (questStatus == QuestStatus.Success)
        {
            return ObjectiveProgressState.Complete;
        }

        if (!string.IsNullOrWhiteSpace(conditionId) && completedConditionIds is not null && completedConditionIds.Contains(conditionId))
        {
            return ObjectiveProgressState.Complete;
        }

        if (questStatus is QuestStatus.Started or QuestStatus.AvailableForFinish)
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
}
