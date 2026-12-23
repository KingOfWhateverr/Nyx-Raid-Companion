using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardIndexEndpoints
{
    internal static async Task HandleIndexTreeAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();
            context.Response.Headers["Cache-Control"] = "no-store";
            if (provider.IsIndexBuildInProgress && !provider.HasCachedIndex)
            {
                await WriteIndexUnavailableOrFailedAsync(context, provider, isBuildFailure: false);
                return;
            }

            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            var resolver = context.RequestServices.GetService<SelectedPmcProfileResolver>();
            var resolved = resolver is null ? null : new SelectedPmcProfileResult(resolver.Resolve(requestedProfileId));
            var outcome = provider.TryResolveTreeForRequest(resolved, out var tree);
            if (outcome != ColdIndexOutcome.Ready || tree is null)
            {
                await WriteIndexUnavailableOrFailedAsync(
                    context,
                    provider,
                    isBuildFailure: outcome == ColdIndexOutcome.BuildFailed);
                return;
            }

            await context.Response.WriteAsJsonAsync(tree);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/index", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_failed" });
        }
    }

    internal static async Task<bool> TryWriteColdBuildResponseAsync(HttpContext context)
    {
        var provider = context.RequestServices.GetService<TaskIndexProvider>();
        if (provider is not { IsIndexBuildInProgress: true, HasCachedIndex: false })
        {
            return false;
        }

        await WriteIndexUnavailableOrFailedAsync(context, provider, isBuildFailure: false);
        return true;
    }

    internal static Task WriteIndexUnavailableOrFailedAsync(
        HttpContext context,
        TaskIndexProvider provider,
        bool isBuildFailure)
    {
        context.Response.StatusCode = isBuildFailure
            ? StatusCodes.Status500InternalServerError
            : StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new
        {
            ok = false,
            error = isBuildFailure ? "index_build_failed" : "index_unavailable_building",
            state = RaidBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot())
        }, RaidBoardEndpointUtilities.JsonOptions);
    }
}
