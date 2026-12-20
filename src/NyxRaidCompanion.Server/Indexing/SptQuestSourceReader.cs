using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class SptQuestSourceReader
{
    private readonly QuestHelper _taskHelper;
    private readonly TaskIndexRuntimeState _runtimeState;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public SptQuestSourceReader(
        QuestHelper taskHelper,
        TaskIndexRuntimeState runtimeState,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        _taskHelper = taskHelper;
        _runtimeState = runtimeState;
        _logger = logger;
    }

    public List<SptQuest> TryReadTasksForIndexBuild()
    {
        try
        {
            return _taskHelper.GetQuestsFromDb();
        }
        catch (SPTarkov.Server.Core.Exceptions.Database.DatabaseNullException)
        {
            if (_runtimeState.ShouldLogDbNotReady())
            {
                _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Database not ready yet; deferring task index build until import completes.");
            }

            return [];
        }
        catch (Exception ex)
        {
            _logger.Error($"{NyxRaidCompanionMod.LogPrefix} Failed to read tasks from DB: {ex}");
            return [];
        }
    }
}
