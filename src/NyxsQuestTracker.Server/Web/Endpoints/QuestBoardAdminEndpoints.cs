using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardAdminEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapPost(QuestBoardRoutes.UnderRoot("api/admin/rebuild"), async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var started = provider.TryKickoffRebuildAsync("manual");

                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.StatusCode = 202;
                var state = QuestBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    started,
                    state
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Manual rebuild endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/admin/rebuild/status"), async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                context.Response.Headers["Cache-Control"] = "no-store";
                var state = QuestBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    state
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Rebuild status endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_status_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });
    }
}
