using NyxRaidCompanion.Server.Status;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardSnapshotCacheTests
{
    [Fact]
    public async Task SnapshotCacheCoalescesConcurrentFactoriesForTheSameProfile()
    {
        var cache = new RaidBoardSnapshotCache();
        var factoryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFactory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var factoryCalls = 0;

        object Factory()
        {
            Interlocked.Increment(ref factoryCalls);
            factoryStarted.TrySetResult();
            releaseFactory.Task.GetAwaiter().GetResult();
            return new object();
        }

        var calls = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => cache.GetOrCreate("status", "profile-a", TimeSpan.FromMinutes(1), Factory)))
            .ToArray();

        await factoryStarted.Task;
        releaseFactory.SetResult();
        var results = await Task.WhenAll(calls);

        Assert.Equal(1, factoryCalls);
        Assert.All(results, result => Assert.Same(results[0], result));
    }

    [Fact]
    public void SnapshotCacheSeparatesCategoriesAndExpiresEntries()
    {
        var cache = new RaidBoardSnapshotCache();
        var status = cache.GetOrCreate("status", "profile-a", TimeSpan.FromMinutes(1), static () => new object());
        var hideout = cache.GetOrCreate("hideout", "profile-a", TimeSpan.FromMinutes(1), static () => new object());
        var expired = cache.GetOrCreate("status", "profile-b", TimeSpan.Zero, static () => new object());
        var replacement = cache.GetOrCreate("status", "profile-b", TimeSpan.FromMinutes(1), static () => new object());

        Assert.NotSame(status, hideout);
        Assert.NotSame(expired, replacement);
    }

    [Fact]
    public void ReuseVetoReplacesFreshSnapshot()
    {
        var cache = new RaidBoardSnapshotCache();
        object Read(Func<object, bool>? canReuse = null) => cache.GetOrCreate("items", "a", TimeSpan.FromMinutes(1), () => new object(), canReuse);
        var first = Read();
        var second = Read(_ => false);
        Assert.NotSame(first, second);
        Assert.Same(second, Read());
    }

    [Fact]
    public void PruningDuringFactoryKeepsActiveSlot()
    {
        var cache = new RaidBoardSnapshotCache();
        var lifetime = TimeSpan.FromMinutes(1);
        var snapshot = cache.GetOrCreate("items", "a", lifetime, () =>
        {
            // Force a pruning pass before the outer factory has published its value.
            typeof(RaidBoardSnapshotCache).GetField("_nextPruneTimestamp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(cache, 0L);
            return cache.GetOrCreate("skills", "a", lifetime, () => new object());
        });
        Assert.Same(snapshot, cache.GetOrCreate("items", "a", lifetime, () => new object()));
    }
}
