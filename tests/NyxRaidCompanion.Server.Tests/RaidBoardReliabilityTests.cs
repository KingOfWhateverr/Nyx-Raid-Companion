using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardReliabilityTests
{
    [Fact]
    public async Task OverlappingRebuildsQueueOneFollowUp()
    {
        var state = new TaskIndexRuntimeState();
        var service = new TaskIndexWarmupService(state, null!, TestLoggerFactory.Create<NyxRaidCompanionMod>());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(service.TryStartBackgroundWork(false, "first", id => () =>
        {
            release.Task.GetAwaiter().GetResult();
            state.TryMarkReady(id);
        }));
        var first = service.CurrentBackgroundWork;
        Assert.False(service.TryKickoffRebuildAsync("locale"));
        Assert.False(service.TryKickoffRebuildAsync("visibility"));
        release.SetResult();
        await first;
        await service.CurrentBackgroundWork;
        // The missing test pipeline fails the second operation before any DB access.
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, state.GetBuildStateSnapshot().State);
        Assert.True(state.TryBeginBuild(false, out var next));
        Assert.Equal(3, next);
    }

    [Fact]
    public async Task BackgroundWorkCoordinatorPublishesOneTaskAndRejectsASecondClaim()
    {
        var state = new TaskIndexRuntimeState();
        var service = new TaskIndexWarmupService(state, null!, null!);
        var workStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var firstStarted = service.TryStartBackgroundWork(
            blockIfReady: false,
            trigger: "test",
            operationId => () =>
            {
                workStarted.TrySetResult();
                releaseWork.Task.GetAwaiter().GetResult();
                state.TryMarkReady(operationId);
            });

        await workStarted.Task;
        var publishedWork = service.CurrentBackgroundWork;
        var secondStarted = service.TryStartBackgroundWork(
            blockIfReady: false,
            trigger: "test-duplicate",
            _ => static () => { });

        Assert.True(firstStarted);
        Assert.False(secondStarted);
        Assert.False(publishedWork.IsCompleted);

        releaseWork.SetResult();
        await publishedWork;

        Assert.Equal(TaskIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
    }

    [Fact]
    public void EndpointFailureLoggingDoesNotPropagateLoggerFailures()
    {
        var logger = TestLoggerFactory.CreateThrowing<NyxRaidCompanionMod>();

        var exception = Record.Exception(() => RaidBoardEndpointUtilities.LogFailureRateLimited(
            logger,
            $"test-{Guid.NewGuid():N}",
            new InvalidOperationException("contained")));

        Assert.Null(exception);
    }
}
