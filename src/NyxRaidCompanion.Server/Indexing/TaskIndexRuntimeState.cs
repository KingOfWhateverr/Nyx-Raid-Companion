using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class TaskIndexRuntimeState
{
    public enum BuildState
    {
        NotStarted = 0,
        Building = 1,
        Ready = 2,
        Failed = 3,
    }

    public const int MaxCachedFilterSignatures = 16;

    // Interlocked.CompareExchange publishes _buildStatus transitions so polls need not wait for a build.
    // The _gate lock keeps cached indexes, trees and their LRU order in sync across locale and filter changes.
    private readonly object _gate = new();
    private readonly Dictionary<string, FilterCacheEntry> _entriesByFilter = new(StringComparer.Ordinal);
    private readonly List<string> _filterLruOrder = new(MaxCachedFilterSignatures);

    private int _startupWarmCompleted;
    private int _dbNotReadyLogged;
    private int _startupRebuildWarningLogged;
    private long _nextBuildOperationId;

    private BuildStatusSnapshot _buildStatus = BuildStatusSnapshot.NotStarted;

    public object Gate => _gate;

    public bool IsBuildInProgress => System.Threading.Volatile.Read(ref _buildStatus).State == BuildState.Building;

    public bool HasCachedIndex
    {
        get
        {
            lock (_gate)
            {
                return _entriesByFilter.Count > 0;
            }
        }
    }

    public bool TryGetCachedIndex(string filterSignature, out TaskIndexResponseDto cachedIndex)
    {
        var key = filterSignature ?? string.Empty;
        lock (_gate)
        {
            if (_entriesByFilter.TryGetValue(key, out var entry))
            {
                TouchFilterLru(key);
                cachedIndex = entry.IndexSnapshot.Index;
                return true;
            }
        }

        cachedIndex = null!;
        return false;
    }

    public bool HasCachedIndexForDifferentFilter(string filterSignature)
    {
        var key = filterSignature ?? string.Empty;
        lock (_gate)
        {
            return _entriesByFilter.Count > 0 && !_entriesByFilter.ContainsKey(key);
        }
    }

    public bool TryGetCachedIndexByContentHash(string contentHash, out TaskIndexResponseDto cachedIndex)
    {
        if (string.IsNullOrEmpty(contentHash))
        {
            cachedIndex = null!;
            return false;
        }

        lock (_gate)
        {
            foreach (var entry in _entriesByFilter.Values)
            {
                if (entry.IndexSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal)
                    || entry.IndexSnapshot.Index.IndexVersion.Equals(contentHash, StringComparison.Ordinal))
                {
                    cachedIndex = entry.IndexSnapshot.Index;
                    return true;
                }
            }
        }

        cachedIndex = null!;
        return false;
    }

    internal bool TryGetMostRecentCachedIndex(
        out string filterSignature,
        [NotNullWhen(true)] out TaskIndexResponseDto? cachedIndex)
    {
        lock (_gate)
        {
            for (var i = _filterLruOrder.Count - 1; i >= 0; i--)
            {
                var key = _filterLruOrder[i];
                if (_entriesByFilter.TryGetValue(key, out var entry))
                {
                    filterSignature = key;
                    cachedIndex = entry.IndexSnapshot.Index;
                    return true;
                }
            }
        }

        filterSignature = string.Empty;
        cachedIndex = null;
        return false;
    }

    internal bool TryGetAnyCachedTree([NotNullWhen(true)] out TaskTreeIndexResponseDto? cachedTree)
    {
        lock (_gate)
        {
            for (var i = _filterLruOrder.Count - 1; i >= 0; i--)
            {
                var key = _filterLruOrder[i];
                if (_entriesByFilter.TryGetValue(key, out var entry) && entry.TreeSnapshot is not null)
                {
                    cachedTree = entry.TreeSnapshot.Tree;
                    return true;
                }
            }
        }

        cachedTree = null;
        return false;
    }

    internal IReadOnlyList<string> GetCachedFilterSignatures()
    {
        lock (_gate)
        {
            return [.. _entriesByFilter.Keys];
        }
    }

    public bool TryGetCachedTreeForFilter(string filterSignature, out TaskTreeIndexResponseDto cachedTree)
    {
        var key = filterSignature ?? string.Empty;
        lock (_gate)
        {
            if (_entriesByFilter.TryGetValue(key, out var entry)
                && entry.TreeSnapshot is not null
                && entry.TreeSnapshot.ContentHash.Equals(entry.IndexSnapshot.ContentHash, StringComparison.Ordinal))
            {
                TouchFilterLru(key);
                cachedTree = entry.TreeSnapshot.Tree;
                return true;
            }
        }

        cachedTree = null!;
        return false;
    }

    public bool TryGetCachedTree(string contentHash, out TaskTreeIndexResponseDto cachedTree)
    {
        if (string.IsNullOrEmpty(contentHash))
        {
            cachedTree = null!;
            return false;
        }

        lock (_gate)
        {
            foreach (var entry in _entriesByFilter.Values)
            {
                if (entry.TreeSnapshot is not null
                    && entry.TreeSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
                {
                    cachedTree = entry.TreeSnapshot.Tree;
                    return true;
                }
            }
        }

        cachedTree = null!;
        return false;
    }

    public void InvalidateCache()
    {
        lock (_gate)
        {
            _entriesByFilter.Clear();
            _filterLruOrder.Clear();
        }
    }

    public void ClearCaches() => InvalidateCache();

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
        => TryMarkBuildStartedIfNotBuilding(out _);

    internal bool TryMarkBuildStartedIfNotBuilding(out long operationId)
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (current.State == BuildState.Building)
            {
                operationId = 0;
                return false;
            }

            var started = BuildStatusSnapshot.Started(
                System.Threading.Interlocked.Increment(ref _nextBuildOperationId));
            if (ReferenceEquals(System.Threading.Interlocked.CompareExchange(ref _buildStatus, started, current), current))
            {
                operationId = started.OperationId;
                return true;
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
        => TryTransitionOperation(
            operationId,
            BuildState.Ready,
            lastError: null,
            resetTimestamps: false,
            requireBuildingState: true);

    public void MarkReadyIfNotReady()
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (current.State is BuildState.Ready or BuildState.Building or BuildState.Failed)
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

    internal bool TryMarkNotStarted(long operationId)
        => TryTransitionOperation(operationId, BuildState.NotStarted, lastError: null, resetTimestamps: true);

    public bool TryMarkStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref _startupWarmCompleted, 1) == 0;

    public void ResetStartupWarmCompleted() => System.Threading.Interlocked.Exchange(ref _startupWarmCompleted, 0);

    public bool ShouldLogDbNotReady() => System.Threading.Interlocked.Exchange(ref _dbNotReadyLogged, 1) == 0;

    public bool ShouldLogStartupRebuildWarning() => System.Threading.Interlocked.Exchange(ref _startupRebuildWarningLogged, 1) == 0;

    public void StoreSuccessfulBuild(
        TaskIndexResponseDto dto,
        string contentHash,
        string filterSignature)
    {
        var key = filterSignature ?? string.Empty;
        var indexSnapshot = new IndexCacheSnapshot(dto, contentHash, key);

        lock (_gate)
        {
            TreeCacheSnapshot? preservedTree = null;
            if (_entriesByFilter.TryGetValue(key, out var existingEntry)
                && existingEntry.TreeSnapshot is not null
                && existingEntry.TreeSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
            {
                preservedTree = existingEntry.TreeSnapshot;
            }
            else
            {
                foreach (var candidate in _entriesByFilter.Values)
                {
                    if (candidate.TreeSnapshot is not null
                        && candidate.TreeSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
                    {
                        preservedTree = candidate.TreeSnapshot;
                        break;
                    }
                }
            }

            if (!_entriesByFilter.ContainsKey(key) && _entriesByFilter.Count >= MaxCachedFilterSignatures)
            {
                var oldestKey = _filterLruOrder[0];
                _filterLruOrder.RemoveAt(0);
                _entriesByFilter.Remove(oldestKey);
            }

            _entriesByFilter[key] = new FilterCacheEntry(indexSnapshot, preservedTree);
            TouchFilterLru(key);
        }
    }

    public void StoreTree(string filterSignature, string contentHash, TaskTreeIndexResponseDto tree)
    {
        var key = filterSignature ?? string.Empty;
        var treeSnapshot = new TreeCacheSnapshot(tree, contentHash);

        lock (_gate)
        {
            if (_entriesByFilter.TryGetValue(key, out var existingEntry)
                && existingEntry.IndexSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
            {
                _entriesByFilter[key] = existingEntry with { TreeSnapshot = treeSnapshot };
                TouchFilterLru(key);
            }

            for (var i = 0; i < _filterLruOrder.Count; i++)
            {
                var otherKey = _filterLruOrder[i];
                if (!otherKey.Equals(key, StringComparison.Ordinal)
                    && _entriesByFilter.TryGetValue(otherKey, out var sibling)
                    && sibling.TreeSnapshot is null
                    && sibling.IndexSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
                {
                    _entriesByFilter[otherKey] = sibling with { TreeSnapshot = treeSnapshot };
                }
            }
        }
    }

    public void StoreTree(TaskTreeIndexResponseDto tree, string contentHash)
    {
        var treeSnapshot = new TreeCacheSnapshot(tree, contentHash);
        lock (_gate)
        {
            for (var i = 0; i < _filterLruOrder.Count; i++)
            {
                var key = _filterLruOrder[i];
                if (_entriesByFilter.TryGetValue(key, out var entry)
                    && entry.IndexSnapshot.ContentHash.Equals(contentHash, StringComparison.Ordinal))
                {
                    _entriesByFilter[key] = entry with { TreeSnapshot = treeSnapshot };
                }
            }
        }
    }

    private void TouchFilterLru(string key)
    {
        _filterLruOrder.Remove(key);
        _filterLruOrder.Add(key);
    }

    private bool TryTransitionOperation(
        long operationId,
        BuildState nextState,
        string? lastError,
        bool resetTimestamps,
        bool requireBuildingState = false)
    {
        while (true)
        {
            var current = System.Threading.Volatile.Read(ref _buildStatus);
            if (operationId == 0 || current.OperationId != operationId)
            {
                return false;
            }

            if (requireBuildingState && current.State != BuildState.Building)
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

    private sealed record FilterCacheEntry(
        IndexCacheSnapshot IndexSnapshot,
        TreeCacheSnapshot? TreeSnapshot);

    private sealed record IndexCacheSnapshot(
        TaskIndexResponseDto Index,
        string ContentHash,
        string FilterSignature);

    private sealed record TreeCacheSnapshot(TaskTreeIndexResponseDto Tree, string ContentHash);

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
