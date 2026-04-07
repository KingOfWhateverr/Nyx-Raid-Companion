using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class QuestBoardObjectiveLineFactory
{
    private const string MissingDescriptionText = "(No description)";

    internal static IReadOnlyList<QuestBoardQuestObjectiveLineModel> CreateFromRows(IReadOnlyList<Row> objectiveRows)
    {
        var lines = new List<QuestBoardQuestObjectiveLineModel>(objectiveRows.Count);
        for (var index = 0; index < objectiveRows.Count; index++)
        {
            var row = objectiveRows[index];
            lines.Add(new QuestBoardQuestObjectiveLineModel(
                ObjectiveId: row.Objective.ObjectiveId ?? string.Empty,
                ConditionId: row.Objective.ConditionId ?? string.Empty,
                ObjectiveNumber: row.ObjectiveNumber ?? string.Empty,
                Map: row.Objective.Map,
                Text: row.Objective.ConditionText ?? MissingDescriptionText,
                IsOptional: row.IsOptional,
                IsOffMap: false,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, objectiveRows.Count)));
        }

        return lines;
    }

    internal static IReadOnlyList<QuestBoardQuestObjectiveLineModel> CreateFromQuestObjectives(
        string questId,
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        IReadOnlyDictionary<string, string> objectiveNumberByQuestAndCondition,
        string activeMapKey,
        string unresolvedSectionKey)
    {
        var lines = new List<QuestBoardQuestObjectiveLineModel>();
        var flattened = QuestBoardViewModelShared.FlattenObjectives(objectives).ToList();
        for (var index = 0; index < flattened.Count; index++)
        {
            var objective = flattened[index];
            var conditionId = objective.ConditionId ?? string.Empty;
            objectiveNumberByQuestAndCondition.TryGetValue(string.Concat(questId, "::", conditionId), out var objectiveNumber);

            var shouldApplyOffMapGray = !string.IsNullOrWhiteSpace(activeMapKey)
                && !string.Equals(activeMapKey, unresolvedSectionKey, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(activeMapKey, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase);
            var isOffMap = shouldApplyOffMapGray && !ObjectiveContainsMapKey(objective.Map, activeMapKey);

            lines.Add(new QuestBoardQuestObjectiveLineModel(
                ObjectiveId: objective.ObjectiveId ?? string.Empty,
                ConditionId: conditionId,
                ObjectiveNumber: objectiveNumber ?? string.Empty,
                Map: objective.Map,
                Text: objective.ConditionText ?? MissingDescriptionText,
                IsOptional: string.IsNullOrWhiteSpace(objectiveNumber),
                IsOffMap: isOffMap,
                ShowDividerAfter: QuestBoardViewModelShared.ShouldShowObjectiveDividerAfter(index, flattened.Count)));
        }

        return lines;
    }

    private static bool ObjectiveContainsMapKey(MapRefDto? map, string activeMapKey)
    {
        if (map is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(map.Id)
            && string.Equals(QuestBoardRenderHelpers.NormalizeMapBucketId(map.Id) ?? map.Id, activeMapKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (map.Ids is null)
        {
            return false;
        }

        foreach (var mapId in map.Ids)
        {
            if (string.Equals(QuestBoardRenderHelpers.NormalizeMapBucketId(mapId) ?? mapId, activeMapKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
