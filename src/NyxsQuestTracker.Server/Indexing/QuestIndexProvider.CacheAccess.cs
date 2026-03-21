using System.Diagnostics.CodeAnalysis;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    /// <summary>
    /// Try to get the currently cached quest index without triggering a build.
    /// </summary>
    public bool TryGetCached([NotNullWhen(true)] out QuestIndexResponseDto? cached)
    {
        if (_runtimeState.CachedIndex is not null)
        {
            cached = _runtimeState.CachedIndex;
            return true;
        }

        cached = null;
        return false;
    }

    /// <summary>
    /// Try to get the currently cached v2 tree index without triggering a build.
    /// </summary>
    public bool TryGetCachedTree([NotNullWhen(true)] out QuestTreeIndexResponseDto? cachedTree)
    {
        if (_runtimeState.CachedTree is not null)
        {
            cachedTree = _runtimeState.CachedTree;
            return true;
        }

        cachedTree = null;
        return false;
    }
}
