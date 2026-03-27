using System;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardUiEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.Root, context => RenderQuestBoardPageAsync(context, logger));

        app.MapGet(QuestBoardRoutes.UnderRoot("css/site.css"), async context =>
        {
            context.Response.ContentType = "text/css; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
            await context.Response.WriteAsync(QuestBoardPageCss.Css);
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("ping"), async context =>
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, nowUtc = DateTime.UtcNow.ToString("O") });
        });
    }
    private static async System.Threading.Tasks.Task RenderQuestBoardPageAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
            var mapLocale = context.RequestServices.GetRequiredService<MapLocaleResolver>();
            var traderLocale = context.RequestServices.GetRequiredService<TraderLocaleResolver>();
            var traderAvatars = context.RequestServices.GetRequiredService<TraderAvatarResolver>();
            var displayNameResolver = context.RequestServices.GetRequiredService<SptDisplayNameResolver>();
            var forceRebuild = QuestBoardEndpointUtilities.ParseBool(context.Request.Query["rebuild"].FirstOrDefault(), defaultValue: false);
            var url = context.Request.Path + context.Request.QueryString;

            var view = context.Request.Query["view"].FirstOrDefault();
            var progress = context.Request.Query["progress"].FirstOrDefault();
            var selection = QuestBoardViewSelection.Parse(view, progress);
            QuestIndexProvider.IndexBuildStateSnapshot? indexState = null;
            if (selection.ViewKey == QuestBoardViewKey.Settings)
            {
                indexState = provider.GetIndexBuildStateSnapshot();
            }

            var snapshot = provider.GetOrBuildTree(forceRebuild);

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsync(QuestBoardPageRenderer.Render(url, snapshot, mapLocale, traderLocale, traderAvatars, displayNameResolver, indexState: indexState));
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] UI render failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "ui_render_failed" });
        }
    }

}
