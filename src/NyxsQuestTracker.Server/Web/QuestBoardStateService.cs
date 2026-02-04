using System;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Web;

/// <summary>
/// Server-side state service for the QuestBoard UI.
/// <para>
/// This service exists to decouple the UI from HTTP compression behavior.
/// Components/pages should render from in-process snapshots.
/// </para>
/// </summary>
[Injectable]
public sealed class QuestBoardStateService
{
    private readonly QuestIndexProvider _indexProvider;
    /// <summary>
    /// Creates a state service that serves cached index snapshots to UI/API callers.
    /// </summary>
    /// <param name="indexProvider">Index provider used to build and cache snapshots.</param>
    public QuestBoardStateService(QuestIndexProvider indexProvider)
    {
        _indexProvider = indexProvider;
    }

    /// <summary>
    /// Fired when a snapshot is refreshed.
    /// </summary>
    public event Action? OnUpdated;

    /// <summary>
    /// Gets the current quest index snapshot (builds on demand).
    /// </summary>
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

    /// <summary>
    /// Gets the current quest tree snapshot (builds on demand).
    /// </summary>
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
