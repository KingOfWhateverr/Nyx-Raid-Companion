using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardUiEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.Root, context => RenderQuestBoardPageAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("css/site.css"), WriteSiteCssAsync);
        app.MapGet(QuestBoardRoutes.UnderRoot("js/{asset}"), WriteScriptAssetAsync);
        app.MapGet(QuestBoardRoutes.UnderRoot("ping"), WritePingAsync);
    }

    private static async Task RenderQuestBoardPageAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

            var selection = ReadViewSelection(context);
            var snapshot = provider.GetOrBuildTree(forceRebuild);
            QuestIndexProvider.IndexBuildStateSnapshot? indexState = null;
            if (selection.ViewKey == QuestBoardViewKey.Settings)
            {
                indexState = provider.GetIndexBuildStateSnapshot();
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsync(
                QuestBoardPageRenderer.Render(
                    url,
                    snapshot,
                    mapLocale,
                    traderLocale,
                    traderAvatars,
                    displayNameResolver,
                    indexState: indexState));
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] UI render failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "ui_render_failed" });
        }
    }

    private static Task WriteSiteCssAsync(HttpContext context)
    {
        context.Response.ContentType = "text/css; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
        return context.Response.WriteAsync(QuestBoardPageCss.Css);
    }


    private static Task WriteScriptAssetAsync(HttpContext context)
    {
        var asset = context.Request.RouteValues["asset"]?.ToString();
        var script = asset switch
        {
            "preference.js" => QuestBoardPreferenceScript.Value,
            "header-offset.js" => QuestBoardHeaderOffsetScript.Value,
            "live-state.js" => QuestBoardLiveStateScript.Value,
            "settings.js" => QuestBoardSettingsScript.Value,
            "graph.js" => QuestBoardGraphScript.Value,
            _ => null
        };

        if (script is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return context.Response.WriteAsJsonAsync(new { ok = false, error = "asset_not_found" });
        }

        context.Response.ContentType = "application/javascript; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
        return context.Response.WriteAsync(script);
    }

    private static Task WritePingAsync(HttpContext context)
    {
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new { ok = true, nowUtc = DateTime.UtcNow.ToString("O") });
    }

    private static QuestBoardViewSelection ReadViewSelection(HttpContext context)
    {
        var view = context.Request.Query["view"].FirstOrDefault();
        var progress = context.Request.Query["progress"].FirstOrDefault();
        return QuestBoardViewSelection.Parse(view, progress);
    }
}
