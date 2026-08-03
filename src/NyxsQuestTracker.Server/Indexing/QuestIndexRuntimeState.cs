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

    private readonly object _gate = new();

    private IndexCacheSnapshot? _indexCache;
    private TreeCacheSnapshot? _treeCache;

    private int _startupWarmCompleted;
    private int _dbNotReadyLogged;
    private int _startupRebuildWarningLogged;
    private long _nextBuildOperationId;

    private BuildStatusSnapshot _buildStatus = BuildStatusSnapshot.NotStarted;

    public object Gate => _gate;

    public QuestIndexResponseDto? CachedIndex => System.Threading.Volatile.Read(ref _indexCache)?.Index;

    public string? CachedIndexContentHash => System.Threading.Volatile.Read(ref _indexCache)?.ContentHash;

    public string? CachedFilterSignature => System.Threading.Volatile.Read(ref _indexCache)?.FilterSignature;

    public QuestTreeIndexResponseDto? CachedTree => System.Threading.Volatile.Read(ref _treeCache)?.Tree;

    public string? CachedTreeContentHash => System.Threading.Volatile.Read(ref _treeCache)?.ContentHash;

    public ConditionDiagnosticsResponseDto? CachedConditionDiagnostics =>
        System.Threading.Volatile.Read(ref _indexCache)?.ConditionDiagnostics;

    public MinLevelDiagnosticsResponseDto? CachedMinLevelDiagnostics =>
        System.Threading.Volatile.Read(ref _indexCache)?.MinLevelDiagnostics;

    public bool IsBuildInProgress => System.Threading.Volatile.Read(ref _buildStatus).State == BuildState.Building;

    public bool HasCachedIndex => System.Threading.Volatile.Read(ref _indexCache) is not null;

    public bool TryGetCachedIndex(string filterSignature, out QuestIndexResponseDto cachedIndex)
    {
        var snapshot = System.Threading.Volatile.Read(ref _indexCache);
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
        var snapshot = System.Threading.Volatile.Read(ref _indexCache);
        return snapshot is not null && !snapshot.FilterSignature.Equals(filterSignature, StringComparison.Ordinal);
    }

    public bool TryGetCachedIndexByContentHash(string contentHash, out QuestIndexResponseDto cachedIndex)
    {
        var snapshot = System.Threading.Volatile.Read(ref _indexCache);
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
        var snapshot = System.Threading.Volatile.Read(ref _treeCache);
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
        return System.Threading.Volatile.Read(ref _indexCache)?.ConditionDiagnostics
            ?? new ConditionDiagnosticsResponseDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            MapCatalog: mapCatalog,
            ConditionTypes: [],
            UnknownConditionTypes: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            MapResolutionStats: new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
    }

    public MinLevelDiagnosticsResponseDto GetMinLevelDiagnosticsOrDefault(int maxValidLevel)
    {
        return System.Threading.Volatile.Read(ref _indexCache)?.MinLevelDiagnostics
            ?? new MinLevelDiagnosticsResponseDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            MaxValidLevel: maxValidLevel,
            InvalidExtractedCount: 0,
            InvalidExtracted: []);
    }

    public (BuildState State, long StartedUtcTicks, long CompletedUtcTicks, string? LastError) GetBuildStateSnapshot()
    {
        var snapshot = System.Threading.Volatile.Read(ref _buildStatus);
        return (
            snapshot.State,
            snapshot.StartedUtcTicks,
            snapshot.CompletedUtcTicks,
            snapshot.LastError);
    }

    public bool TryBeginBuild(bool blockIfReady)
        => TryBeginBuild(blockIfReady, out _);

    internal bool TryBeginBuild(bool blockIfReady, out long operationId)
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (current.State == BuildState.Building || (blockIfReady && current.State == BuildState.Ready))
            {
                operationId = 0;
                return false;
            }

            var next = BuildStatusSnapshot.Started(
                System.Threading.Interlocked.Increment(ref _nextBuildOperationId));
            var previous = System.Threading.Interlocked.CompareExchange(ref _buildStatus, next, current);
            if (!ReferenceEquals(previous, current))
            {
                continue;
            }

            operationId = next.OperationId;
            return true;
        }
    }

    public void MarkBuildStarted()
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (current.State == BuildState.Building)
            {
                return;
            }

            var started = BuildStatusSnapshot.Started(
                System.Threading.Interlocked.Increment(ref _nextBuildOperationId));
            if (ReferenceEquals(System.Threading.Interlocked.CompareExchange(ref _buildStatus, started, current), current))
            {
                return;
            }
        }
    }

    public void MarkReady()
    {
        var current = System.Threading.Volatile.Read(ref _buildStatus);
        var ready = new BuildStatusSnapshot(
            current.OperationId,
            BuildState.Ready,
            current.StartedUtcTicks,
            DateTime.UtcNow.Ticks,
            null);
        System.Threading.Interlocked.CompareExchange(
            ref _buildStatus,
            ready,
            current);
    }

    internal bool TryMarkReady(long operationId)
        => TryTransitionOperation(operationId, BuildState.Ready, lastError: null, resetTimestamps: false);

    public void MarkReadyIfNotReady()
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (current.State is BuildState.Ready or BuildState.Building)
            {
                return;
            }

            var ready = new BuildStatusSnapshot(
                current.OperationId,
                BuildState.Ready,
                current.StartedUtcTicks,
                DateTime.UtcNow.Ticks,
                null);
            if (ReferenceEquals(System.Threading.Interlocked.CompareExchange(ref _buildStatus, ready, current), current))
            {
                return;
            }
        }
    }

    public void MarkFailed(string error)
    {
        var current = System.Threading.Volatile.Read(ref _buildStatus);
        var failed = new BuildStatusSnapshot(
            current.OperationId,
            BuildState.Failed,
            current.StartedUtcTicks,
            DateTime.UtcNow.Ticks,
            error);
        System.Threading.Interlocked.CompareExchange(
            ref _buildStatus,
            failed,
            current);
    }

    internal bool TryMarkFailed(long operationId, string error)
        => TryTransitionOperation(operationId, BuildState.Failed, error, resetTimestamps: false);

    public void MarkNotStarted()
    {
        var current = System.Threading.Volatile.Read(ref _buildStatus);
        System.Threading.Interlocked.CompareExchange(ref _buildStatus, BuildStatusSnapshot.NotStarted, current);
    }

    internal bool TryMarkNotStarted(long operationId)
        => TryTransitionOperation(operationId, BuildState.NotStarted, lastError: null, resetTimestamps: true);

    public bool TryMarkStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref _startupWarmCompleted, 1) == 0;

    public void ResetStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref _startupWarmCompleted, 0);

    public bool ShouldLogDbNotReady() => System.Threading.Interlocked.Exchange(ref _dbNotReadyLogged, 1) == 0;

    public bool ShouldLogStartupRebuildWarning() => System.Threading.Interlocked.Exchange(ref _startupRebuildWarningLogged, 1) == 0;

    public void StoreSuccessfulBuild(
        QuestIndexResponseDto dto,
        string contentHash,
        string filterSignature,
        ConditionDiagnosticsResponseDto conditionDiagnostics,
        MinLevelDiagnosticsResponseDto minLevelDiagnostics)
    {
        var previous = System.Threading.Volatile.Read(ref _indexCache);
        System.Threading.Volatile.Write(
            ref _indexCache,
            new IndexCacheSnapshot(
                dto,
                contentHash,
                filterSignature,
                conditionDiagnostics,
                minLevelDiagnostics));

        if (previous is null || !previous.ContentHash.Equals(contentHash, StringComparison.Ordinal))
        {
            System.Threading.Volatile.Write(ref _treeCache, null);
        }
    }

    public void StoreTree(QuestTreeIndexResponseDto tree, string contentHash)
    {
        System.Threading.Volatile.Write(ref _treeCache, new TreeCacheSnapshot(tree, contentHash));
    }

    private bool TryTransitionOperation(
        long operationId,
        BuildState nextState,
        string? lastError,
        bool resetTimestamps)
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (operationId == 0 || current.OperationId != operationId)
            {
                return false;
            }

            var next = new BuildStatusSnapshot(
                current.OperationId,
                nextState,
                resetTimestamps ? 0 : current.StartedUtcTicks,
                resetTimestamps ? 0 : DateTime.UtcNow.Ticks,
                lastError);
            if (ReferenceEquals(System.Threading.Interlocked.CompareExchange(ref _buildStatus, next, current), current))
            {
                return true;
            }
        }
    }

    private sealed record IndexCacheSnapshot(
        QuestIndexResponseDto Index,
        string ContentHash,
        string FilterSignature,
        ConditionDiagnosticsResponseDto ConditionDiagnostics,
        MinLevelDiagnosticsResponseDto MinLevelDiagnostics);

    private sealed record TreeCacheSnapshot(QuestTreeIndexResponseDto Tree, string ContentHash);

    private sealed record BuildStatusSnapshot(
        long OperationId,
        BuildState State,
        long StartedUtcTicks,
        long CompletedUtcTicks,
        string? LastError)
    {
        public static BuildStatusSnapshot NotStarted { get; } = new(0, BuildState.NotStarted, 0, 0, null);

        public static BuildStatusSnapshot Started(long operationId)
            => new(operationId, BuildState.Building, DateTime.UtcNow.Ticks, 0, null);
    }
}
