using System;
using System.Collections.Generic;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestGraphNodeProjector
{
    internal static List<QuestBoardGlobalGraphNodeModel> Build(
        GraphBuildData graph,
        IReadOnlyDictionary<string, (int X, int Y)> positions,
        Func<string, string?> globalLocaleValue)
    {
        var nodes = new List<QuestBoardGlobalGraphNodeModel>(graph.Topo.Count);
        foreach (var questId in graph.Topo)
        {
            if (!positions.TryGetValue(questId, out var position)
                || !graph.QuestById.TryGetValue(questId, out var quest)
                || !graph.PlacementsByQuestId.TryGetValue(questId, out var placement))
            {
                continue;
            }

            nodes.Add(new QuestBoardGlobalGraphNodeModel(
                PaneKey: quest.QuestId,
                QuestId: quest.QuestId,
                StatusQuestIds: new[] { quest.QuestId },
                TraderId: quest.TraderId,
                Title: QuestBoardViewModelShared.Trunc(
                    QuestBoardViewModelShared.ResolveQuestDisplayName(quest.QuestId, quest.Title, globalLocaleValue),
                    46),
                Meta: quest.MinLevel.HasValue
                    ? $"Lv {quest.MinLevel.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}+"
                    : "Lv ?",
                IsCollector: string.Equals(quest.QuestId, CollectorItemsFilter.CollectorQuestId, StringComparison.OrdinalIgnoreCase),
                IsEventQuest: quest.Event is not null,
                IsBackbone: placement.Role == GraphNodeRole.Backbone,
                IsChapterRoot: placement.Role == GraphNodeRole.ChapterRoot,
                IsDetachedRoot: placement.Role == GraphNodeRole.DetachedRoot,
                X: position.X,
                Y: position.Y,
                Width: QuestGraphLayoutMetrics.NodeWidth,
                Height: QuestGraphLayoutMetrics.NodeHeight,
                StatusBadgeX: position.X + 92,
                StatusBadgeY: position.Y + 46,
                EventBadgeX: position.X + QuestGraphLayoutMetrics.NodeWidth - 62,
                EventBadgeY: position.Y + 6));
        }

        return nodes;
    }
}
