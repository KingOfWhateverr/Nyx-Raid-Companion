using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Tests.TestSupport;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

[Collection("MetadataCache")]
public sealed class TaskIndexWarmupServiceTests
{
    [Fact]
    public async Task OverlappingRebuildsQueueOneFollowUp()
    {
        var state = new TaskIndexRuntimeState();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var triggers = new List<string?>();
        var pipeline = new TaskIndexBuildPipeline(state, null!, null!, logger)
        {
            BuildOverride = (force, trigger) =>
            {
                if (!force) throw new InvalidOperationException();
                triggers.Add(trigger);
                started.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                var index = TaskIndexFixtures.CreateEmptyIndex(trigger!);
                state.StoreSuccessfulBuild(index, index.IndexVersion, "profile");
                return (index, ColdIndexOutcome.Ready);
            }
        };
        var service = new TaskIndexWarmupService(state, pipeline, logger);
        Assert.True(service.TryKickoffRebuildAsync("manual"));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var first = service.CurrentBackgroundWork;
        try
        {
            Assert.False(service.TryKickoffRebuildAsync("locale"));
            Assert.False(service.TryKickoffRebuildAsync("visibility"));
        }
        finally { release.Set(); }
        await first;
        await service.CurrentBackgroundWork;
        Assert.Equal(["manual", "visibility"], triggers);
        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
        Assert.True(state.TryGetCachedIndex("profile", out var cached));
        Assert.Equal("visibility", cached.IndexVersion);
    }

    [Fact]
    public async Task StartupRetriesWhenDatabaseBecomesAvailable()
    {
        var state = new TaskIndexRuntimeState();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        int attempts = 0;
        var pipeline = new TaskIndexBuildPipeline(state, null!, null!, logger)
        {
            BuildOverride = (force, trigger) =>
            {
                if (force || trigger != "startup") throw new InvalidOperationException();
                var index = TaskIndexFixtures.CreateEmptyIndex("v1");
                if (++attempts == 1) return (index, ColdIndexOutcome.DbNotReady);
                state.StoreSuccessfulBuild(index, "v1", "default");
                return (index, ColdIndexOutcome.Ready);
            }
        };
        var service = new TaskIndexWarmupService(state, pipeline, logger);
        service.KickoffStartupWarmAsync();
        await service.CurrentBackgroundWork;
        Assert.Equal(TaskIndexRuntimeState.BuildState.NotStarted, state.GetBuildStateSnapshot().State);
        service.KickoffStartupWarmAsync();
        await service.CurrentBackgroundWork;
        Assert.Equal(2, attempts);
        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }
}
