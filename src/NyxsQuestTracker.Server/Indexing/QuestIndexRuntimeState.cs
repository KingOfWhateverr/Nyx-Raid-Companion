using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestIndexRuntimeState
{
    public enum BuildState
    {
        NotStarted = 0,
        Building = 1,
        Ready = 2,
        Failed = 3,
    }

    private static readonly object s_gate = new();

    private static IndexCacheSnapshot? s_indexCache;
    private static TreeCacheSnapshot? s_treeCache;

    private static int s_startupWarmCompleted;
    private static int s_dbNotReadyLogged;
    private static int s_startupRebuildWarningLogged;

    private static int s_indexBuildState = (int)BuildState.NotStarted;
    private static long s_indexBuildStartedUtcTicks;
    private static long s_indexBuildCompletedUtcTicks;
    private static string? s_indexBuildLastError;

    public object Gate => s_gate;

    public QuestIndexResponseDto? CachedIndex => System.Threading.Volatile.Read(ref s_indexCache)?.Index;

    public string? CachedIndexContentHash => System.Threading.Volatile.Read(ref s_indexCache)?.ContentHash;

    public string? CachedFilterSignature => System.Threading.Volatile.Read(ref s_indexCache)?.FilterSignature;

    public QuestTreeIndexResponseDto? CachedTree => System.Threading.Volatile.Read(ref s_treeCache)?.Tree;

    public string? CachedTreeContentHash => System.Threading.Volatile.Read(ref s_treeCache)?.ContentHash;

    public ConditionDiagnosticsResponseDto? CachedConditionDiagnostics =>
        System.Threading.Volatile.Read(ref s_indexCache)?.ConditionDiagnostics;

    public MinLevelDiagnosticsResponseDto? CachedMinLevelDiagnostics =>
        System.Threading.Volatile.Read(ref s_indexCache)?.MinLevelDiagnostics;

    public bool IsBuildInProgress => (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState) == BuildState.Building;

    public bool HasCachedIndex => System.Threading.Volatile.Read(ref s_indexCache) is not null;

    public bool TryGetCachedIndex(string filterSignature, out QuestIndexResponseDto cachedIndex)
    {
        var snapshot = System.Threading.Volatile.Read(ref s_indexCache);
        if (snapshot is not null && snapshot.FilterSignature.Equals(filterSignature, StringComparison.Ordinal))
        {
            cachedIndex = snapshot.Index;
            return true;
        }

        cachedIndex = null!;
        return false;
    }

    public bool HasCachedIndexForDifferentFilter(string filterSignature)
    {
        var snapshot = System.Threading.Volatile.Read(ref s_indexCache);
        return snapshot is not null && !snapshot.FilterSignature.Equals(filterSignature, StringComparison.Ordinal);
    }

    public bool TryGetCachedIndexByContentHash(string contentHash, out QuestIndexResponseDto cachedIndex)
    {
        var snapshot = System.Threading.Volatile.Read(ref s_indexCache);
        if (snapshot is not null && snapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            cachedIndex = snapshot.Index;
            return true;
        }

        cachedIndex = null!;
        return false;
    }

    public bool TryGetCachedTree(string contentHash, out QuestTreeIndexResponseDto cachedTree)
    {
        var snapshot = System.Threading.Volatile.Read(ref s_treeCache);
        if (snapshot is not null && snapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            cachedTree = snapshot.Tree;
            return true;
        }

        cachedTree = null!;
        return false;
    }

    public ConditionDiagnosticsResponseDto GetConditionDiagnosticsOrDefault(MapCatalogDiagnosticsDto mapCatalog)
    {
        return System.Threading.Volatile.Read(ref s_indexCache)?.ConditionDiagnostics
            ?? new ConditionDiagnosticsResponseDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            MapCatalog: mapCatalog,
            ConditionTypes: [],
            UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
    }

    public MinLevelDiagnosticsResponseDto GetMinLevelDiagnosticsOrDefault(int maxValidLevel)
    {
        return System.Threading.Volatile.Read(ref s_indexCache)?.MinLevelDiagnostics
            ?? new MinLevelDiagnosticsResponseDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            MaxValidLevel: maxValidLevel,
            InvalidExtractedCount: 0,
            InvalidExtracted: []);
    }

    public (BuildState State, long StartedUtcTicks, long CompletedUtcTicks, string? LastError) GetBuildStateSnapshot()
    {
        return (
            (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState),
            System.Threading.Volatile.Read(ref s_indexBuildStartedUtcTicks),
            System.Threading.Volatile.Read(ref s_indexBuildCompletedUtcTicks),
            System.Threading.Volatile.Read(ref s_indexBuildLastError));
    }

    public bool TryBeginBuild(bool blockIfReady)
    {
        while (true)
        {
            var state = (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
            if (state == BuildState.Building || (blockIfReady && state == BuildState.Ready))
            {
                return false;
            }

            var previous = (BuildState)System.Threading.Interlocked.CompareExchange(
                ref s_indexBuildState,
                (int)BuildState.Building,
                (int)state);
            if (previous != state)
            {
                continue;
            }

            RecordBuildStarted();
            return true;
        }
    }

    public void MarkBuildStarted()
    {
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)BuildState.Building);
        RecordBuildStarted();
    }

    private static void RecordBuildStarted()
    {
        System.Threading.Volatile.Write(ref s_indexBuildStartedUtcTicks, DateTime.UtcNow.Ticks);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, 0);
        System.Threading.Volatile.Write(ref s_indexBuildLastError, null);
    }

    public void MarkReady()
    {
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)BuildState.Ready);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
    }

    public void MarkReadyIfNotReady()
    {
        var state = (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
        if (state is BuildState.Ready or BuildState.Building)
        {
            return;
        }

        MarkReady();
    }

    public void MarkFailed(string error)
    {
        System.Threading.Volatile.Write(ref s_indexBuildLastError, error);
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)BuildState.Failed);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
    }

    public void MarkNotStarted()
    {
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)BuildState.NotStarted);
        System.Threading.Volatile.Write(ref s_indexBuildCompletedUtcTicks, DateTime.UtcNow.Ticks);
    }

    public bool TryMarkStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref s_startupWarmCompleted, 1) == 0;

    public void ResetStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref s_startupWarmCompleted, 0);

    public bool ShouldLogDbNotReady() => System.Threading.Interlocked.Exchange(ref s_dbNotReadyLogged, 1) == 0;

    public bool ShouldLogStartupRebuildWarning() => System.Threading.Interlocked.Exchange(ref s_startupRebuildWarningLogged, 1) == 0;

    public void StoreSuccessfulBuild(
        QuestIndexResponseDto dto,
        string contentHash,
        string filterSignature,
        ConditionDiagnosticsResponseDto conditionDiagnostics,
        MinLevelDiagnosticsResponseDto minLevelDiagnostics)
    {
        var previous = System.Threading.Volatile.Read(ref s_indexCache);
        System.Threading.Volatile.Write(
            ref s_indexCache,
            new IndexCacheSnapshot(
                dto,
                contentHash,
                filterSignature,
                conditionDiagnostics,
                minLevelDiagnostics));

        if (previous is null || !previous.ContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            System.Threading.Volatile.Write(ref s_treeCache, null);
        }
    }

    public void StoreTree(QuestTreeIndexResponseDto tree, string contentHash)
    {
        System.Threading.Volatile.Write(ref s_treeCache, new TreeCacheSnapshot(tree, contentHash));
    }

    private sealed record IndexCacheSnapshot(
        QuestIndexResponseDto Index,
        string ContentHash,
        string FilterSignature,
        ConditionDiagnosticsResponseDto ConditionDiagnostics,
        MinLevelDiagnosticsResponseDto MinLevelDiagnostics);

    private sealed record TreeCacheSnapshot(QuestTreeIndexResponseDto Tree, string ContentHash);
}
