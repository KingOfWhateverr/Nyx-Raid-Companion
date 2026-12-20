using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskObjectiveExtractor
{
    private readonly TaskIndexBuilder _owner;
    private readonly TaskFailRuleExtractor _failRuleExtractor = new();

    public TaskObjectiveExtractor(TaskIndexBuilder owner)
    {
        _owner = owner;
    }

    public TaskObjectiveBuildModel Extract(
        TaskDefinitionBuildModel definition,
        IReadOnlyDictionary<string, string?> taskNameHintsById,
        MapResolutionCounters mapResolutionCounters,
        TaskIndexBuilder.BuildDiagnostics diagnostics)
    {
        var finishRoots = SerializeConditionRoots(definition.TaskId, definition.FinishConditions, "finish", diagnostics);
        var failRoots = SerializeConditionRoots(definition.TaskId, definition.FailConditions, "fail", diagnostics);

        var objectives = BuildObjectives(finishRoots, definition.TaskId, "Finish", diagnostics);
        var failObjectives = BuildObjectives(failRoots, definition.TaskId, "Fail", diagnostics);
        IReadOnlyList<TaskFailRuleDto> failRules;
        try
        {
            failRules = _failRuleExtractor.Extract(failRoots);
        }
        catch (Exception ex)
        {
            var msg = $"Failed to extract fail rules for task {definition.TaskId}: {ex.Message}";
            diagnostics.TaskIsolationWarnings.Add(msg);
            _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
            failRules = Array.Empty<TaskFailRuleDto>();
        }

        WarnOnEmptyRoots(definition.TaskId, objectives, failObjectives);

        objectives = _owner.PopulateObjectiveTexts(definition.TaskId, objectives, taskNameHintsById, isFailObjectiveSet: false);
        failObjectives = _owner.PopulateObjectiveTexts(definition.TaskId, failObjectives, taskNameHintsById, isFailObjectiveSet: true);
        objectives = _owner.PopulateObjectiveItemLabels(objectives);
        failObjectives = _owner.PopulateObjectiveItemLabels(failObjectives);

        var failMapResolutionCounters = new MapResolutionCounters();
        objectives = _owner.FinalizeObjectives(definition.TaskId, definition.DbLocation, objectives, mapResolutionCounters);
        failObjectives = _owner.FinalizeObjectives(definition.TaskId, definition.DbLocation, failObjectives, failMapResolutionCounters);
        mapResolutionCounters.RecordFailCounters(failMapResolutionCounters);

        return new TaskObjectiveBuildModel(
            objectives,
            failObjectives,
            failRules,
            objectives.Count,
            objectives.Sum(o => o.Leaves.Count),
            TaskIndexBuilder.DeriveDisplayLocation(objectives));
    }

    private List<JsonElement> SerializeConditionRoots(
        string taskId,
        IReadOnlyList<object?> conditions,
        string category,
        TaskIndexBuilder.BuildDiagnostics diagnostics)
    {
        var roots = new List<JsonElement>(conditions.Count);
        foreach (var condition in conditions)
        {
            try
            {
                if (condition is null)
                {
                    throw new InvalidOperationException($"Task {taskId} has null {category} condition root.");
                }

                roots.Add(_owner.SerializeToJsonElement(condition));
            }
            catch (Exception ex)
            {
                var typeName = condition?.GetType().FullName ?? "null";
                var msg = $"Failed to serialize {category} condition ({typeName}) for task {taskId}: {ex.Message}";
                diagnostics.BuildErrors.Add(msg);
                _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
            }
        }

        return roots;
    }

    private IReadOnlyList<TaskIndexObjectiveDto> BuildObjectives(
        IReadOnlyList<JsonElement> roots,
        string taskId,
        string category,
        TaskIndexBuilder.BuildDiagnostics diagnostics)
    {
        try
        {
            return ConditionFlattener.BuildObjectives(roots, diagnostics.UnknownConditionTypes);
        }
        catch (TaskDataBoundsException ex)
        {
            var msg = $"{category} condition bounds error for task {taskId}: {ex.Message} (path={ex.Path}, conditionType={ex.ConditionType})";
            diagnostics.BuildErrors.Add(msg);
            _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
            return Array.Empty<TaskIndexObjectiveDto>();
        }
        catch (Exception ex)
        {
            var msg = $"Failed to flatten {category} objectives for task {taskId}: {ex.Message}";
            diagnostics.BuildErrors.Add(msg);
            _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} {msg}");
            return Array.Empty<TaskIndexObjectiveDto>();
        }
    }

    private void WarnOnEmptyRoots(
        string taskId,
        IReadOnlyList<TaskIndexObjectiveDto> objectives,
        IReadOnlyList<TaskIndexObjectiveDto> failObjectives)
    {
        for (var i = 0; i < objectives.Count; i++)
        {
            if (objectives[i].Leaves.Count == 0)
            {
                _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Empty objective root emitted (taskId={taskId}, rootConditionId={objectives[i].RootConditionId}, rootConditionType={objectives[i].RootConditionType}).");
            }
        }

        for (var i = 0; i < failObjectives.Count; i++)
        {
            if (failObjectives[i].Leaves.Count == 0)
            {
                _owner._logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Empty fail objective root emitted (taskId={taskId}, rootConditionId={failObjectives[i].RootConditionId}, rootConditionType={failObjectives[i].RootConditionType}).");
            }
        }
    }
}
