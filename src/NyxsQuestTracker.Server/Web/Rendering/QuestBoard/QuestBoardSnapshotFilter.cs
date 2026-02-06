using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardSnapshotFilter
{
    internal static QuestTreeIndexResponseDto ApplyVisibleQuestFilter(
        QuestTreeIndexResponseDto snapshot,
        IReadOnlySet<string>? visibleQuestIds)
    {
        if (visibleQuestIds is null || visibleQuestIds.Count == 0)
        {
            return snapshot;
        }

        var filteredTraders = snapshot.Traders
            .Select(t =>
            {
                var quests = t.Quests
                    .Where(q => !string.IsNullOrWhiteSpace(q.QuestId) && visibleQuestIds.Contains(q.QuestId))
                    .ToList();

                return quests.Count == 0 ? null : t with { Quests = quests };
            })
            .Where(t => t is not null)
            .Select(t => t!)
            .ToList();

        var questCount = filteredTraders.Sum(t => t.Quests.Count);
        var leafCount = filteredTraders.Sum(t => t.Quests.Sum(q => CountNodes(q.Objectives)));

        return snapshot with
        {
            Traders = filteredTraders,
            Stats = snapshot.Stats with
            {
                TraderCount = filteredTraders.Count,
                QuestCount = questCount,
                LeafCount = leafCount
            }
        };
    }

    private static int CountNodes(IReadOnlyList<QuestConditionNodeDto>? nodes)
    {
        if (nodes is null || nodes.Count == 0) return 0;
        var count = 0;
        var stack = new Stack<QuestConditionNodeDto>(nodes);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            count++;
            if (n.Children is { Count: > 0 })
            {
                for (var i = 0; i < n.Children.Count; i++)
                {
                    stack.Push(n.Children[i]);
                }
            }
        }
        return count;
    }
}
