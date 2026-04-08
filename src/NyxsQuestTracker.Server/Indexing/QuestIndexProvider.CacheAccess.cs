using System.Diagnostics.CodeAnalysis;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    public bool TryGetCached([NotNullWhen(true)] out QuestIndexResponseDto? cached)
    {
        cached = _runtimeState.CachedIndex;
        return cached is not null;
    }

    public bool TryGetCachedTree([NotNullWhen(true)] out QuestTreeIndexResponseDto? cachedTree)
    {
        cachedTree = _runtimeState.CachedTree;
        return cachedTree is not null;
    }
}
