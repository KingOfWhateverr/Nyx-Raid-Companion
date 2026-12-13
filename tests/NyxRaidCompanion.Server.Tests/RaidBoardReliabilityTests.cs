using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardReliabilityTests
{
    [Fact]
    public async Task BackgroundWorkCoordinatorPublishesOneTaskAndRejectsASecondClaim()
    {
        var state = new QuestIndexRuntimeState();
        var service = new QuestIndexWarmupService(state, null!, null!);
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

        Assert.Equal(QuestIndexRuntimeState.BuildState.Ready, state.GetBuildStateSnapshot().State);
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
