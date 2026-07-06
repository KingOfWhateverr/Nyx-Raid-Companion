using System;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Web;

// UI components read in-process snapshots from here instead of coupling themselves to HTTP response behavior.
[Injectable(InjectionType.Singleton)]
public sealed class QuestBoardStateService
{
    private readonly QuestIndexProvider _indexProvider;

    public QuestBoardStateService(QuestIndexProvider indexProvider)
    {
        _indexProvider = indexProvider;
    }

    public event Action? OnUpdated;

    public QuestIndexResponseDto GetIndexSnapshot(bool forceRebuild = false)
    {
        if (!forceRebuild && _indexProvider.TryGetCached(out var cached))
        {
            return cached!;
        }

        var dto = _indexProvider.GetOrBuild(forceRebuild);
        if (forceRebuild)
        {
            OnUpdated?.Invoke();
        }

        return dto;
    }

    public QuestTreeIndexResponseDto GetTreeSnapshot(bool forceRebuild = false)
    {
        var dto = _indexProvider.GetOrBuildTree(forceRebuild);
        if (forceRebuild)
        {
            OnUpdated?.Invoke();
        }

        return dto;
    }
}
