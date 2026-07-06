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

    private static QuestIndexResponseDto? s_cached;
    private static string? s_cachedIndexContentHash;
    private static string? s_cachedFilterSignature;

    private static QuestTreeIndexResponseDto? s_cachedTree;
    private static string? s_cachedTreeContentHash;

    private static ConditionDiagnosticsResponseDto? s_cachedConditionDiagnostics;
    private static MinLevelDiagnosticsResponseDto? s_cachedMinLevelDiagnostics;

    private static int s_startupWarmCompleted;
    private static int s_dbNotReadyLogged;
    private static int s_startupRebuildWarningLogged;

    private static int s_indexBuildState = (int)BuildState.NotStarted;
    private static long s_indexBuildStartedUtcTicks;
    private static long s_indexBuildCompletedUtcTicks;
    private static string? s_indexBuildLastError;

    public object Gate => s_gate;

    public QuestIndexResponseDto? CachedIndex
    {
        get => s_cached;
        set => s_cached = value;
    }

    public string? CachedIndexContentHash
    {
        get => s_cachedIndexContentHash;
        set => s_cachedIndexContentHash = value;
    }

    public string? CachedFilterSignature
    {
        get => s_cachedFilterSignature;
        set => s_cachedFilterSignature = value;
    }

    public QuestTreeIndexResponseDto? CachedTree
    {
        get => s_cachedTree;
        set => s_cachedTree = value;
    }

    public string? CachedTreeContentHash
    {
        get => s_cachedTreeContentHash;
        set => s_cachedTreeContentHash = value;
    }

    public ConditionDiagnosticsResponseDto? CachedConditionDiagnostics
    {
        get => s_cachedConditionDiagnostics;
        set => s_cachedConditionDiagnostics = value;
    }

    public MinLevelDiagnosticsResponseDto? CachedMinLevelDiagnostics
    {
        get => s_cachedMinLevelDiagnostics;
        set => s_cachedMinLevelDiagnostics = value;
    }

    public bool IsBuildInProgress => (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState) == BuildState.Building;

    public bool HasCachedIndex => s_cached is not null;

    public bool TryGetCachedIndex(string filterSignature, out QuestIndexResponseDto cachedIndex)
    {
        if (s_cached is not null &&
            s_cachedFilterSignature is not null &&
            s_cachedFilterSignature.Equals(filterSignature, StringComparison.Ordinal))
        {
            cachedIndex = s_cached;
            return true;
        }

        cachedIndex = null!;
        return false;
    }

    public bool HasCachedIndexForDifferentFilter(string filterSignature)
    {
        return s_cached is not null
            && s_cachedFilterSignature is not null
            && !s_cachedFilterSignature.Equals(filterSignature, StringComparison.Ordinal);
    }

    public bool TryGetCachedIndexByContentHash(string contentHash, out QuestIndexResponseDto cachedIndex)
    {
        if (s_cached is not null &&
            s_cachedIndexContentHash is not null &&
            s_cachedIndexContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            cachedIndex = s_cached;
            return true;
        }

        cachedIndex = null!;
        return false;
    }

    public bool TryGetCachedTree(string contentHash, out QuestTreeIndexResponseDto cachedTree)
    {
        if (s_cachedTree is not null &&
            s_cachedTreeContentHash is not null &&
            s_cachedTreeContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            cachedTree = s_cachedTree;
            return true;
        }

        cachedTree = null!;
        return false;
    }

    public void UpdatePersistedIndexContentHash(string contentHash)
    {
        lock (s_gate)
        {
            s_cachedIndexContentHash = contentHash;
        }
    }

    public ConditionDiagnosticsResponseDto GetConditionDiagnosticsOrDefault(MapCatalogDiagnosticsDto mapCatalog)
    {
        lock (s_gate)
        {
            return s_cachedConditionDiagnostics ?? new ConditionDiagnosticsResponseDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                MapCatalog: mapCatalog,
                ConditionTypes: [],
                UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
        }
    }

    public MinLevelDiagnosticsResponseDto GetMinLevelDiagnosticsOrDefault(int maxValidLevel)
    {
        lock (s_gate)
        {
            return s_cachedMinLevelDiagnostics ?? new MinLevelDiagnosticsResponseDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                MaxValidLevel: maxValidLevel,
                InvalidExtractedCount: 0,
                InvalidExtracted: []);
        }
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
        var state = (BuildState)System.Threading.Volatile.Read(ref s_indexBuildState);
        if (state == BuildState.Building || (blockIfReady && state == BuildState.Ready))
        {
            return false;
        }

        var previous = (BuildState)System.Threading.Interlocked.Exchange(ref s_indexBuildState, (int)BuildState.Building);
        if (previous == BuildState.Building || (blockIfReady && previous == BuildState.Ready))
        {
            return false;
        }

        MarkBuildStarted();
        return true;
    }

    public void MarkBuildStarted()
    {
        System.Threading.Volatile.Write(ref s_indexBuildState, (int)BuildState.Building);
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
        s_cached = dto;
        s_cachedIndexContentHash = contentHash;
        s_cachedFilterSignature = filterSignature;
        s_cachedConditionDiagnostics = conditionDiagnostics;
        s_cachedMinLevelDiagnostics = minLevelDiagnostics;
    }

    public void StoreTree(QuestTreeIndexResponseDto tree, string contentHash)
    {
        s_cachedTree = tree;
        s_cachedTreeContentHash = contentHash;
    }
}
