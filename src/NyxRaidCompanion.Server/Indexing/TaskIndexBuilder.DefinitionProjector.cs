using NyxRaidCompanion.Server.Status;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskDefinitionProjector
{
    private readonly TaskIndexBuilder _owner;

    public TaskDefinitionProjector(TaskIndexBuilder owner)
    {
        _owner = owner;
    }

    public TaskDefinitionBuildModel Project(
        SptQuest task,
        SptTaskConfigProvider.TaskConfigSnapshot taskConfig,
        int maxValidTaskLevel)
    {
        var taskId = task.Id.ToString();
        var requiredSide = taskConfig.TryGetRequiredSideOverride(taskId) ?? TaskIndexBuilder.NormalizeRequiredSide(task.Side);

        var internalTaskName = task.QuestName ?? taskId;
        var nameLocaleKey = task.Name ?? task.QuestName ?? taskId;
        var displayTaskName = _owner._displayNameResolver.TaskNameOrId(taskId, nameLocaleKey);

        string? dbLocation;
        try { dbLocation = task.Location; }
        catch { dbLocation = null; }

        string? traderId;
        try { traderId = task.TraderId.ToString(); }
        catch { traderId = null; }

        var finishConditions = task.Conditions?.AvailableForFinish ?? [];
        var startConditions = task.Conditions?.AvailableForStart ?? [];
        var failConditions = task.Conditions?.Fail ?? [];
        var minLevel = TaskIndexBuilder.ExtractMinLevel(startConditions, maxValidTaskLevel);

        return new TaskDefinitionBuildModel(
            task,
            taskId,
            internalTaskName,
            nameLocaleKey,
            displayTaskName,
            traderId,
            dbLocation,
            requiredSide,
            minLevel,
            startConditions,
            finishConditions,
            failConditions);
    }
}
