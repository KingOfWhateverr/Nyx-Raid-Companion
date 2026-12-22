using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Status;

// Each slot runs one factory at a time so parallel polls share a profile scan.
// Snapshot providers allow two seconds of reuse unless their version checks fail sooner.
[Injectable(InjectionType.Singleton)]
public sealed class RaidBoardSnapshotCache
{
    private static readonly long PruneIntervalTicks = 2 * Stopwatch.Frequency;

    private readonly object _gate = new();
    private readonly Dictionary<string, CacheSlot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private long _nextPruneTimestamp;

    public void Clear()
    {
        lock (_gate)
        {
            _slots.Clear();
        }
    }

    internal T GetOrCreate<T>(
        string category,
        string? profileId,
        TimeSpan lifetime,
        Func<T> factory,
        Func<T, bool>? canReuse = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(factory);

        var normalizedCategory = string.IsNullOrWhiteSpace(category) ? "snapshot" : category.Trim();
        var normalizedProfileId = string.IsNullOrWhiteSpace(profileId) ? "<none>" : profileId.Trim();
        var key = $"{normalizedCategory}|{normalizedProfileId}";
        CacheSlot slot;
        lock (_gate)
        {
            PruneExpiredSlots();
            if (!_slots.TryGetValue(key, out var existing))
            {
                existing = new CacheSlot();
                _slots.Add(key, existing);
            }

            slot = existing;
            slot.Users++;
        }

        try
        {
            return slot.GetOrCreate(lifetime, factory, canReuse);
        }
        finally
        {
            lock (_gate)
            {
                slot.Users--;
            }
        }
    }

    private void PruneExpiredSlots()
    {
        var now = Stopwatch.GetTimestamp();
        if (now < _nextPruneTimestamp)
        {
            return;
        }

        _nextPruneTimestamp = now + PruneIntervalTicks;
        foreach (var key in _slots.Where(entry => entry.Value.Users == 0 && entry.Value.IsExpired(now))
                     .Select(entry => entry.Key).ToArray())
        {
            _slots.Remove(key);
        }
    }

    private sealed class CacheSlot
    {
        private readonly object _gate = new();
        private object? _value;
        private long _expiresAtTimestamp;

        // Accessed under the cache gate. Idle slots can be removed without racing a factory.
        public int Users { get; set; }

        public bool IsExpired(long now) => now >= _expiresAtTimestamp;

        public T GetOrCreate<T>(TimeSpan lifetime, Func<T> factory, Func<T, bool>? canReuse)
            where T : class
        {
            lock (_gate)
            {
                var now = Stopwatch.GetTimestamp();
                if (_value is T cached && now < _expiresAtTimestamp && (canReuse is null || canReuse(cached)))
                {
                    return cached;
                }

                var created = factory();
                _value = created;
                var lifetimeTicks = (long)Math.Max(0, lifetime.TotalSeconds * Stopwatch.Frequency);
                _expiresAtTimestamp = Stopwatch.GetTimestamp() + lifetimeTicks;
                return created;
            }
        }
    }
}
