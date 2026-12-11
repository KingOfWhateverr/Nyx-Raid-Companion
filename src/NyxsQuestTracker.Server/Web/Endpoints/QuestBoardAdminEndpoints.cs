using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Achievements;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardAdminEndpoints
{
    internal static async Task HandleManualRebuildAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            context.RequestServices.GetService<HideoutCatalogFileService>()?.Invalidate();
            context.RequestServices.GetService<HideoutProductionCatalogFileService>()?.Invalidate();
            context.RequestServices.GetService<SptTraderAssortOfferCatalog>()?.Invalidate();
            context.RequestServices.GetService<SptAchievementCatalog>()?.Invalidate();
            context.RequestServices.GetService<QuestBoardSnapshotCache>()?.Clear();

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
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Manual rebuild endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    internal static async Task HandleRebuildStatusAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Rebuild status endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_status_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }
}
