using NyxsQuestTracker.Server.Status;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardSnapshotCacheTests
{
    [Fact]
    public async Task SnapshotCacheCoalescesConcurrentFactoriesForTheSameProfile()
    {
        var cache = new QuestBoardSnapshotCache();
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
        var cache = new QuestBoardSnapshotCache();
        var status = cache.GetOrCreate("status", "profile-a", TimeSpan.FromMinutes(1), static () => new object());
        var hideout = cache.GetOrCreate("hideout", "profile-a", TimeSpan.FromMinutes(1), static () => new object());
        var expired = cache.GetOrCreate("status", "profile-b", TimeSpan.Zero, static () => new object());
        var replacement = cache.GetOrCreate("status", "profile-b", TimeSpan.FromMinutes(1), static () => new object());

        Assert.NotSame(status, hideout);
        Assert.NotSame(expired, replacement);
    }
}
