using System;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardProgressEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.UnderRoot("api/profiles"), async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<ProfileCatalogProvider>();
                var dto = provider.Build();

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Profiles endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "profiles_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/status"), async context =>
        {
            try
            {
                var profileId = context.Request.Query["profileId"].FirstOrDefault();
                var provider = context.RequestServices.GetRequiredService<ProfileQuestStatusSnapshotProvider>();
                var dto = provider.BuildStatusSnapshot(profileId);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Status endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "status_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/hideout"), async context =>
        {
            try
            {
                var profileId = context.Request.Query["profileId"].FirstOrDefault();
                var provider = context.RequestServices.GetRequiredService<ProfileHideoutProgressSnapshotProvider>();
                var dto = provider.Build(profileId);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Hideout endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "hideout_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/skills"), async context =>
        {
            try
            {
                var profileId = context.Request.Query["profileId"].FirstOrDefault();
                var provider = context.RequestServices.GetRequiredService<ProfileSkillProgressSnapshotProvider>();
                var dto = provider.Build(profileId);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] Skills endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "skills_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });
    }
}
