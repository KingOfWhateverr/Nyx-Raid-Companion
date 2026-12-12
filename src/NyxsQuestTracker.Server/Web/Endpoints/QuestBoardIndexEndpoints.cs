using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardIndexEndpoints
{
    internal static async Task HandleIndexTreeAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead))
            {
                return;
            }

            var forceRebuild = QuestBoardEndpointUtilities.GetBoolParam(context, bodyRead.Document, "rebuild", defaultValue: false);
            if (await QuestBoardEndpointUtilities.RejectGetMutationAsync(context, forceRebuild))
            {
                return;
            }

            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
            if (!await TryEnsureIndexAvailableAsync(context, provider, forceRebuild))
            {
                return;
            }

            var tree = provider.GetOrBuildTree(forceRebuild: false);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(tree);
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/index", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_failed" });
        }
    }

    private static async Task<bool> TryEnsureIndexAvailableAsync(HttpContext context, QuestIndexProvider provider, bool forceRebuild)
    {
        if (forceRebuild)
        {
            return await TryCompleteForcedRebuildAsync(
                context,
                provider,
                trigger: "api_index",
                requireBuildAfterCurrent: false);
        }

        if (!provider.IsIndexBuildInProgress || provider.TryGetCached(out _))
        {
            return true;
        }

        context.Response.StatusCode = 503;
        context.Response.Headers["Cache-Control"] = "no-store";
        await context.Response.WriteAsJsonAsync(new
        {
            ok = false,
            error = "index_unavailable_building",
            state = provider.GetIndexBuildStateSnapshot()
        }, QuestBoardEndpointUtilities.DumpJsonOptions);
        return false;
    }

    private static async Task<bool> TryCompleteForcedRebuildAsync(
        HttpContext context,
        QuestIndexProvider provider,
        string trigger,
        bool requireBuildAfterCurrent)
    {
        if (provider.IsIndexBuildInProgress)
        {
            if (!await TryAwaitActiveBuildAsync(context, provider))
            {
                return false;
            }

            if (!requireBuildAfterCurrent)
            {
                return await WriteBuildFailureIfNeededAsync(context, provider);
            }
        }

        var started = provider.TryKickoffRebuildAsync(trigger);
        var work = provider.CurrentBackgroundWork;
        if (!started && provider.IsIndexBuildInProgress)
        {
            if (!await TryAwaitActiveBuildAsync(context, provider))
            {
                return false;
            }
        }
        else if (!await TryAwaitBuildAsync(context, work))
        {
            return false;
        }

        return await WriteBuildFailureIfNeededAsync(context, provider);
    }

    private static async Task<bool> TryAwaitActiveBuildAsync(HttpContext context, QuestIndexProvider provider)
    {
        var current = provider.CurrentBackgroundWork;
        if (!current.IsCompleted && !await TryAwaitBuildAsync(context, current))
        {
            return false;
        }

        try
        {
            while (provider.IsIndexBuildInProgress)
            {
                await Task.Delay(50, context.RequestAborted);
            }

            return true;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> WriteBuildFailureIfNeededAsync(HttpContext context, QuestIndexProvider provider)
    {
        var state = provider.GetIndexBuildStateSnapshot();
        if (!string.Equals(state.State, QuestIndexRuntimeState.BuildState.Ready.ToString(), StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = false,
                error = "index_rebuild_failed",
                state
            }, QuestBoardEndpointUtilities.DumpJsonOptions);
            return false;
        }

        return true;
    }

    private static async Task<bool> TryAwaitBuildAsync(HttpContext context, Task work)
    {
        try
        {
            await work.WaitAsync(context.RequestAborted);
            return true;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return false;
        }
    }
}
