using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexSourceReader
{
    private readonly QuestHelper _questHelper;
    private readonly QuestIndexRuntimeState _runtimeState;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestIndexSourceReader(
        QuestHelper questHelper,
        QuestIndexRuntimeState runtimeState,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _questHelper = questHelper;
        _runtimeState = runtimeState;
        _logger = logger;
    }

    public IReadOnlyList<SptQuest> GetRawQuestsFromDb()
    {
        return _questHelper.GetQuestsFromDb();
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
                _logger.Info("[Nyx''s Quest Tracker] Database not ready yet; deferring quest index build until import completes.");
            }

            return [];
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Failed to read quests from DB: {ex}");
            return [];
        }
    }
}
