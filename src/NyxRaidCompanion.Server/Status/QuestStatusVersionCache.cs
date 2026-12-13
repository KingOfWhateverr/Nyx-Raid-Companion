using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestStatusVersionCache
{
    private readonly object _gate = new();
    private string? _indexVersion;
    private PreparedQuestStatusState _state = PreparedQuestStatusState.Empty;

    internal QuestStatusVersionKeys GetOrCreateVersionKeys(QuestTreeIndexResponseDto tree)
        => GetOrCreateState(tree).VersionKeys;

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
        var questLookup = new Dictionary<string, QuestBranchDto>(StringComparer.OrdinalIgnoreCase);
        var versionQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var versionConditionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

                var questConditionIds = new HashSet<string>(conditionIds, StringComparer.OrdinalIgnoreCase);
                versionQuestIds.Add(questId);
                questLookup.TryAdd(questId, quest);
                versionConditionIds.UnionWith(questConditionIds);
                projectionQuests.Add(new QuestStatusProjectionQuest(questId, objectives.ToArray()));
            }
        }

        return new PreparedQuestStatusState(
            new QuestStatusProjection(
                IndexVersion: tree.IndexVersion ?? string.Empty,
                Quests: projectionQuests.ToArray(),
                QuestCount: projectionQuests.Count,
                ObjectiveCount: objectiveCount),
            new QuestStatusVersionKeys(versionQuestIds, versionConditionIds)
            {
                QuestLookup = questLookup.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
            });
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
        QuestStatusVersionKeys VersionKeys)
    {
        public static PreparedQuestStatusState Empty { get; } = new(
            new QuestStatusProjection(string.Empty, Array.Empty<QuestStatusProjectionQuest>(), 0, 0),
            QuestStatusVersionKeys.Empty);
    }
}

internal sealed record QuestStatusVersionKeys(
    IReadOnlySet<string> QuestIds,
    IReadOnlySet<string> ConditionIds)
{
    internal FrozenDictionary<string, QuestBranchDto> QuestLookup { get; init; } = FrozenDictionary<string, QuestBranchDto>.Empty;

    internal static QuestStatusVersionKeys Empty { get; } = new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase));
}
