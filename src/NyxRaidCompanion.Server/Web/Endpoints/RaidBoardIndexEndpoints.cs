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
            if (provider.IsIndexBuildInProgress && !provider.TryGetCached(out _))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = false,
                    error = "index_unavailable_building",
                    state = RaidBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot())
                }, RaidBoardEndpointUtilities.JsonOptions);
                return;
            }

            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            var resolver = context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>();
            var tree = provider.GetOrBuildTree(new SelectedPmcProfileResult(resolver.Resolve(requestedProfileId)));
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
}
