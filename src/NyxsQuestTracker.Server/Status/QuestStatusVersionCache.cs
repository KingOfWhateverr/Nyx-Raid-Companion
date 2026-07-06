using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Status;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestStatusVersionCache
{
    private readonly object _gate = new();
    private string? _indexVersion;
    private PreparedQuestStatusState _state = PreparedQuestStatusState.Empty;

    public IReadOnlyList<PreparedQuestStatusVersionEntry> GetOrCreate(QuestTreeIndexResponseDto tree)
        => GetOrCreateState(tree).VersionEntries;

    public QuestStatusProjection GetOrCreateProjection(QuestTreeIndexResponseDto tree)
        => GetOrCreateState(tree).Projection;

    private PreparedQuestStatusState GetOrCreateState(QuestTreeIndexResponseDto tree)
    {
        var indexVersion = tree.IndexVersion ?? string.Empty;

        lock (_gate)
        {
            if (string.Equals(_indexVersion, indexVersion, StringComparison.OrdinalIgnoreCase))
            {
                return _state;
            }

            _state = BuildState(tree);
            _indexVersion = indexVersion;
            return _state;
        }
    }

    private static PreparedQuestStatusState BuildState(QuestTreeIndexResponseDto tree)
    {
        var versionEntries = new List<PreparedQuestStatusVersionEntry>();
        var projectionQuests = new List<QuestStatusProjectionQuest>();
        var objectiveCount = 0;

        foreach (var trader in tree.Traders ?? Array.Empty<QuestTreeTraderDto>())
        {
            foreach (var quest in trader.Quests ?? Array.Empty<QuestBranchDto>())
            {
                var questId = quest.QuestId ?? string.Empty;
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                var conditionIds = new List<string>();
                var objectives = new List<QuestStatusProjectionObjective>();
                AppendObjectiveProjection(quest.Objectives, objectives, conditionIds);
                objectiveCount += objectives.Count;

                versionEntries.Add(new PreparedQuestStatusVersionEntry(questId, conditionIds.ToArray()));
                projectionQuests.Add(new QuestStatusProjectionQuest(questId, objectives.ToArray()));
            }
        }

        return new PreparedQuestStatusState(
            new QuestStatusProjection(
                IndexVersion: tree.IndexVersion ?? string.Empty,
                Quests: projectionQuests.ToArray(),
                QuestCount: projectionQuests.Count,
                ObjectiveCount: objectiveCount),
            versionEntries.ToArray());
    }

    private static void AppendObjectiveProjection(
        IReadOnlyList<QuestConditionNodeDto>? roots,
        List<QuestStatusProjectionObjective> objectives,
        List<string> conditionIds)
    {
        if (roots is null || roots.Count == 0)
        {
            return;
        }

        var stack = new Stack<QuestConditionNodeDto>();
        for (var i = roots.Count - 1; i >= 0; i--)
        {
            stack.Push(roots[i]);
        }

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            var conditionId = node.ConditionId ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(conditionId))
            {
                conditionIds.Add(conditionId);
            }

            objectives.Add(new QuestStatusProjectionObjective(
                ObjectiveId: node.ObjectiveId ?? string.Empty,
                ConditionId: conditionId,
                QuestType: node.QuestType,
                RequiredCount: ResolveRequiredCount(node)));

            if (node.Children is null || node.Children.Count == 0)
            {
                continue;
            }

            for (var i = node.Children.Count - 1; i >= 0; i--)
            {
                stack.Push(node.Children[i]);
            }
        }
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

    private sealed record PreparedQuestStatusState(
        QuestStatusProjection Projection,
        IReadOnlyList<PreparedQuestStatusVersionEntry> VersionEntries)
    {
        public static PreparedQuestStatusState Empty { get; } = new(
            new QuestStatusProjection(string.Empty, Array.Empty<QuestStatusProjectionQuest>(), 0, 0),
            Array.Empty<PreparedQuestStatusVersionEntry>());
    }
}

public sealed record PreparedQuestStatusVersionEntry(string QuestId, IReadOnlyList<string> ConditionIds);
