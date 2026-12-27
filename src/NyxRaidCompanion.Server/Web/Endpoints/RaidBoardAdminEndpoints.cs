using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardAdminEndpoints
{
    internal static async Task HandleManualRebuildAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardEndpointUtilities.WriteHostOnlyForbiddenIfRemoteAsync(context))
            {
                return;
            }

            context.RequestServices.GetService<SptLocaleCatalog>()?.Refresh();
            context.RequestServices.GetService<HandbookAssetAndPriceCatalog>()?.Invalidate();
            context.RequestServices.GetService<HideoutCatalogFileService>()?.Invalidate();
            context.RequestServices.GetService<HideoutProductionCatalogFileService>()?.Invalidate();
            context.RequestServices.GetService<HideoutTaskProductionUnlockIndex>()?.Invalidate();
            context.RequestServices.GetService<SptTraderAssortOfferCatalog>()?.Invalidate();
            context.RequestServices.GetService<TraderTaskAssortUnlockIndex>()?.Invalidate();
            context.RequestServices.GetService<TraderTaskServiceUnlockIndex>()?.Invalidate();
            context.RequestServices.GetService<SptLocationMapSignalCatalog>()?.Invalidate();
            context.RequestServices.GetService<SptItemTemplateCatalog>()?.Invalidate();
            context.RequestServices.GetService<Story.StoryAdvisoriesCatalog>()?.Invalidate();
            context.RequestServices.GetService<EventTaskCatalogFileService>()?.Invalidate();
            context.RequestServices.GetService<Story.StoryIndexProvider>()?.Invalidate();
            context.RequestServices.GetService<SptAchievementCatalog>()?.Invalidate();
            context.RequestServices.GetService<TaskSkillRequirementCatalog>()?.Invalidate();
            context.RequestServices.GetService<TaskKeyCatalog>()?.Invalidate();
            context.RequestServices.GetService<TaskMapOverrideCatalog>()?.Invalidate();
            context.RequestServices.GetService<SptMapExfilCatalog>()?.Invalidate();
            context.RequestServices.GetService<TaskIndexBuilder>()?.InvalidateDelayChecksumCache();
            context.RequestServices.GetService<RaidBoardSnapshotCache>()?.Clear();

            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();
            var started = provider.TryKickoffRebuildAsync("manual");

            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.StatusCode = 202;
            var state = RaidBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                started,
                state
            }, RaidBoardEndpointUtilities.JsonOptions);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Manual rebuild endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleRebuildStatusAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();
            context.Response.Headers["Cache-Control"] = "no-store";
            var state = RaidBoardEndpointUtilities.ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                state
            }, RaidBoardEndpointUtilities.JsonOptions);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Rebuild status endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_status_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }
}
