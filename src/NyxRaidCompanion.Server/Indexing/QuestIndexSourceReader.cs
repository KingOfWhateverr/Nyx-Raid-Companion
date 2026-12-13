using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexSourceReader
{
    private readonly QuestHelper _questHelper;
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public QuestIndexSourceReader(
        QuestHelper questHelper,
        QuestIndexRuntimeState runtimeState,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        _questHelper = questHelper;
        _runtimeState = runtimeState;
        _logger = logger;
    }

    public List<SptQuest> TryReadQuestsForIndexBuild()
    {
        try
        {
            return _questHelper.GetQuestsFromDb();
        }
        catch (SPTarkov.Server.Core.Exceptions.Database.DatabaseNullException)
        {
            if (_runtimeState.ShouldLogDbNotReady())
            {
                _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Database not ready yet; deferring quest index build until import completes.");
            }

            return [];
        }
        catch (Exception ex)
        {
            _logger.Error($"{NyxRaidCompanionMod.LogPrefix} Failed to read quests from DB: {ex}");
            return [];
        }
    }
}
