using System.Reflection;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Utils;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardReliabilityTests
{
    [Fact]
    public async Task BackgroundWorkCoordinatorPublishesOneTaskAndRejectsASecondClaim()
    {
        var state = new QuestIndexRuntimeState();
        var service = new QuestIndexWarmupService(state, null!, null!, null!);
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
        var logger = DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, ThrowingLoggerProxy>();

        var exception = Record.Exception(() => QuestBoardEndpointUtilities.LogFailureRateLimited(
            logger,
            $"test-{Guid.NewGuid():N}",
            new InvalidOperationException("contained")));

        Assert.Null(exception);
    }

    [Fact]
    public void PerformanceScopeIgnoresSettingsResolutionFailures()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ThrowingServiceProvider()
        };
        var logger = DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, ThrowingLoggerProxy>();

        var exception = Record.Exception(() =>
        {
            using var scope = QuestBoardPerformanceLogScope.Start(context, logger, "test");
            scope.Set("value", 1);
        });

        Assert.Null(exception);
    }

#pragma warning disable CA1852 // DispatchProxy requires an unsealed proxy base type.
    private class ThrowingLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("logger unavailable");
    }
#pragma warning restore CA1852

    private sealed class ThrowingServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => throw new InvalidOperationException("settings unavailable");
    }
}
