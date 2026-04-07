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
        cached = _runtimeState.CachedIndex;
        return cached is not null;
    }

    /// <summary>
    /// Try to get the currently cached v2 tree index without triggering a build.
    /// </summary>
    public bool TryGetCachedTree([NotNullWhen(true)] out QuestTreeIndexResponseDto? cachedTree)
    {
        cachedTree = _runtimeState.CachedTree;
        return cachedTree is not null;
    }
}
