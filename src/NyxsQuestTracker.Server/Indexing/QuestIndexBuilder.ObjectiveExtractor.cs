using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestObjectiveExtractor
{
    private readonly QuestIndexBuilder _owner;
    private readonly QuestFailRuleExtractor _failRuleExtractor = new();

    public QuestObjectiveExtractor(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestObjectiveBuildModel Extract(
        QuestDefinitionBuildModel definition,
        IReadOnlyDictionary<string, string?> questNameHintsById,
        MapCatalog? mapCatalog,
        MapResolutionCounters mapResolutionCounters,
        QuestIndexDiagnosticsCollector diagnostics)
    {
        var finishRoots = SerializeConditionRoots(definition.QuestId, definition.FinishConditions, "finish", diagnostics);
        var failRoots = SerializeConditionRoots(definition.QuestId, definition.FailConditions, "fail", diagnostics);

        var objectives = BuildObjectives(finishRoots, definition.QuestId, "Finish", diagnostics);
        var failObjectives = BuildObjectives(failRoots, definition.QuestId, "Fail", diagnostics);
        var failRules = _failRuleExtractor.Extract(failRoots);

        WarnOnEmptyRoots(definition.QuestId, objectives, failObjectives);

        objectives = _owner.PopulateObjectiveTexts(definition.QuestId, objectives, questNameHintsById, isFailObjectiveSet: false);
        failObjectives = _owner.PopulateObjectiveTexts(definition.QuestId, failObjectives, questNameHintsById, isFailObjectiveSet: true);
        objectives = _owner.PopulateObjectiveItemLabels(objectives);
        objectives = _owner.FinalizeObjectives(definition.QuestId, definition.DbLocation, objectives, mapCatalog, mapResolutionCounters);
        failObjectives = _owner.FinalizeObjectives(definition.QuestId, definition.DbLocation, failObjectives, mapCatalog, mapResolutionCounters);

        return new QuestObjectiveBuildModel(
            objectives,
            failObjectives,
            failRules,
            objectives.Count,
            objectives.Sum(o => o.Leaves.Count),
            QuestIndexBuilder.DeriveDisplayLocation(objectives));
    }

    private List<JsonElement> SerializeConditionRoots(
        string questId,
        IReadOnlyList<object?> conditions,
        string category,
        QuestIndexDiagnosticsCollector diagnostics)
    {
        var roots = new List<JsonElement>(conditions.Count);
        foreach (var condition in conditions)
        {
            try
            {
                if (condition is null)
                {
                    throw new InvalidOperationException($"Quest {questId} has null {category} condition root.");
                }

                roots.Add(_owner.SerializeToJsonElement(condition));
            }
            catch (Exception ex)
            {
                var typeName = condition?.GetType().FullName ?? "null";
                var msg = $"Failed to serialize {category} condition ({typeName}) for quest {questId}: {ex.Message}";
                diagnostics.BuildErrors.Add(msg);
                _owner._logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
            }
        }

        return roots;
    }

    private IReadOnlyList<QuestIndexObjectiveDto> BuildObjectives(
        IReadOnlyList<JsonElement> roots,
        string questId,
        string category,
        QuestIndexDiagnosticsCollector diagnostics)
    {
        try
        {
            return ConditionFlattener.BuildObjectives(roots, diagnostics.UnknownConditionTypes, diagnostics.ConditionDiagnostics);
        }
        catch (QuestDataBoundsException ex)
        {
            var msg = $"{category} condition bounds error for quest {questId}: {ex.Message} (path={ex.Path}, conditionType={ex.ConditionType})";
            diagnostics.BuildErrors.Add(msg);
            _owner._logger.Error($"[Nyx''s Quest Tracker] {msg}\n{ex}");
            return Array.Empty<QuestIndexObjectiveDto>();
        }
    }

    private void WarnOnEmptyRoots(
        string questId,
        IReadOnlyList<QuestIndexObjectiveDto> objectives,
        IReadOnlyList<QuestIndexObjectiveDto> failObjectives)
    {
        for (var i = 0; i < objectives.Count; i++)
        {
            if (objectives[i].Leaves.Count == 0)
            {
                _owner._logger.Warning($"[Nyx''s Quest Tracker] Empty objective root emitted (questId={questId}, rootConditionId={objectives[i].RootConditionId}, rootConditionType={objectives[i].RootConditionType}).");
            }
        }

        for (var i = 0; i < failObjectives.Count; i++)
        {
            if (failObjectives[i].Leaves.Count == 0)
            {
                _owner._logger.Warning($"[Nyx''s Quest Tracker] Empty fail objective root emitted (questId={questId}, rootConditionId={failObjectives[i].RootConditionId}, rootConditionType={failObjectives[i].RootConditionType}).");
            }
        }
    }
}
