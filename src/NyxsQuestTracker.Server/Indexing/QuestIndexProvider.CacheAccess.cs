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
        if (s_cached is not null)
        {
            cached = s_cached;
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
        if (s_cachedTree is not null)
        {
            cachedTree = s_cachedTree;
            return true;
        }

        cachedTree = null;
        return false;
    }
}
