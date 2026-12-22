using NyxRaidCompanion.Core.Traders;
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

    // Hidden tasks still appear if named and assigned to a regular trader.
    internal static bool IsSideTask(bool story, bool hidden, string? traderId, string? englishName, bool withheld)
        => !story && !withheld && (!hidden || (!TraderIdentityRegistry.IsStoryOnlyNpc(traderId)
            && !string.IsNullOrWhiteSpace(englishName)));

    public bool Include(SptQuest task, SptTaskConfigProvider.TaskConfigSnapshot config)
    {
        var id = task.Id.ToString();
        string? name = null;
        if (task.NotDisplayedQuest == true)
        {
            _owner._displayNameResolver.TryGetEnglishGlobalLocaleValue($"{id} name", out name);
        }

        return IsSideTask(task.IsStoryQuest == true, task.NotDisplayedQuest == true,
            task.TraderId.ToString(), name, config.WithheldTaskIds.Contains(id) || config.RetiredTaskIds.Contains(id));
    }

    public TaskDefinitionBuildModel Project(
        SptQuest task,
        SptTaskConfigProvider.TaskConfigSnapshot taskConfig,
        int maxValidTaskLevel)
    {
        var taskId = task.Id.ToString();
        var requiredSide = taskConfig.TryGetRequiredSideOverride(taskId) ?? TaskIndexBuilder.NormalizeRequiredSide(task.Side);

        var legacyTaskName = TaskIndexBuilder.TryGetLegacyQuestName(task);
        var internalTaskName = legacyTaskName ?? task.Name ?? task.TemplateId ?? taskId;
        var nameLocaleKey = task.Name ?? legacyTaskName ?? taskId;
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
