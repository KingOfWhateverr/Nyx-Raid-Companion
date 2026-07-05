using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

/// <summary>
/// Caches index-derived quest and condition inputs used when computing status versions.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class QuestStatusVersionCache
{
    private readonly object _gate = new();
    private string? _indexVersion;
    private IReadOnlyList<PreparedQuestStatusVersionEntry> _entries = Array.Empty<PreparedQuestStatusVersionEntry>();

    /// <summary>
    /// Gets cached prepared entries for the supplied quest tree index.
    /// </summary>
    public IReadOnlyList<PreparedQuestStatusVersionEntry> GetOrCreate(QuestTreeIndexResponseDto tree)
    {
        var indexVersion = tree.IndexVersion ?? string.Empty;

        lock (_gate)
        {
            if (string.Equals(_indexVersion, indexVersion, StringComparison.OrdinalIgnoreCase))
            {
                return _entries;
            }

            _entries = BuildEntries(tree);
            _indexVersion = indexVersion;
            return _entries;
        }
    }

    private static IReadOnlyList<PreparedQuestStatusVersionEntry> BuildEntries(QuestTreeIndexResponseDto tree)
    {
        var entries = new List<PreparedQuestStatusVersionEntry>();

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
                AppendConditionIds(quest.Objectives, conditionIds);
                entries.Add(new PreparedQuestStatusVersionEntry(questId, conditionIds.ToArray()));
            }
        }

        return entries;
    }

    private static void AppendConditionIds(IReadOnlyList<QuestConditionNodeDto>? roots, List<string> destination)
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
                destination.Add(conditionId);
            }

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
}

/// <summary>
/// Prepared index-derived status-version input for a single quest.
/// </summary>
public sealed record PreparedQuestStatusVersionEntry(string QuestId, IReadOnlyList<string> ConditionIds);
