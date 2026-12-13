using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class RaidBoardSnapshotCache
{
    private readonly ConcurrentDictionary<string, CacheSlot> _slots = new(StringComparer.OrdinalIgnoreCase);

    public void Clear() => _slots.Clear();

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
        var slot = _slots.GetOrAdd($"{normalizedCategory}|{normalizedProfileId}", static _ => new CacheSlot());
        return slot.GetOrCreate(lifetime, factory, canReuse);
    }

    private sealed class CacheSlot
    {
        private readonly object _gate = new();
        private object? _value;
        private long _expiresAtTimestamp;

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
