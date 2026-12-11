using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Achievements;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using NyxsQuestTracker.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardUiEndpoints
{
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    internal static Task RenderQuestBoardPageAsync(HttpContext context)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsync(EmbeddedWebAssets.RenderHtmlShell(), context.RequestAborted);
    }

    internal static Task WriteSiteCssAsync(HttpContext context)
        => WriteEmbeddedAssetAsync(context, EmbeddedWebAssets.TryGetCss());

    internal static Task WriteScriptAssetAsync(HttpContext context)
    {
        var hasAssetRouteValue = context.Request.RouteValues.TryGetValue("asset", out var routeAssetValue);
        var isAppJs = hasAssetRouteValue
            ? string.Equals(routeAssetValue?.ToString(), "app.js", StringComparison.Ordinal)
            : context.Request.Path.Value?.TrimEnd('/').EndsWith("/assets/app.js", StringComparison.OrdinalIgnoreCase) == true;

        if (!isAppJs)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return context.Response.WriteAsJsonAsync(new { ok = false, error = "asset_not_found" });
        }

        return WriteEmbeddedAssetAsync(context, EmbeddedWebAssets.TryGetJs());
    }

    private static async Task WriteEmbeddedAssetAsync(
        HttpContext context,
        (ReadOnlyMemory<byte> Bytes, string ETag, string ContentType) asset)
    {
        if (asset.Bytes.IsEmpty)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "asset_not_found" });
            return;
        }

        context.Response.Headers["Cache-Control"] = ImmutableCacheControl;
        context.Response.Headers.ETag = asset.ETag;

        if (MatchesIfNoneMatch(context.Request.Headers.IfNoneMatch, asset.ETag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        context.Response.ContentType = asset.ContentType;
        context.Response.ContentLength = asset.Bytes.Length;
        await context.Response.Body.WriteAsync(asset.Bytes, context.RequestAborted);
    }

    private static bool MatchesIfNoneMatch(Microsoft.Extensions.Primitives.StringValues headerValues, string etag)
    {
        foreach (var raw in headerValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (var candidate in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.Equals(candidate, etag, StringComparison.Ordinal)
                    || string.Equals(candidate, "*", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static async Task WriteMapBannerAsync(HttpContext context)
    {
        var mapId = context.Request.RouteValues["mapId"]?.ToString();
        if (!QuestBoardUiMetadataHelper.TryResolveMapBannerAsset(mapId, out var asset) || asset is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return;
        }

        await WriteCachedImageAssetAsync(context, asset);
    }

    internal static async Task WriteTraderAvatarAsync(HttpContext context)
    {
        var traderId = context.Request.RouteValues["traderId"]?.ToString();
        var traderAvatars = context.RequestServices.GetRequiredService<TraderAvatarResolver>();
        if (!traderAvatars.TryGetAvatarFilePath(traderId, out var filePath) ||
            !QuestBoardUiMetadataHelper.TryDescribeAssetFile(filePath, out var asset) ||
            asset is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return;
        }

        await WriteCachedImageAssetAsync(context, asset);
    }

    internal static async Task WriteAchievementIconAsync(HttpContext context)
    {
        var achievementId = context.Request.RouteValues["achievementId"]?.ToString();
        var achievementIcons = context.RequestServices.GetRequiredService<AchievementIconResolver>();
        if (!achievementIcons.TryGetIconFilePath(achievementId, out var filePath) ||
            !QuestBoardUiMetadataHelper.TryDescribeAssetFile(filePath, out var asset) ||
            asset is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return;
        }

        await WriteCachedImageAssetAsync(context, asset);
    }

    internal static async Task WriteMetaAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
            var mapLocale = context.RequestServices.GetRequiredService<MapLocaleResolver>();
            var traderLocale = context.RequestServices.GetRequiredService<TraderLocaleResolver>();
            var traderAvatars = context.RequestServices.GetRequiredService<TraderAvatarResolver>();
            var displayNameResolver = context.RequestServices.GetRequiredService<SptDisplayNameResolver>();
            var progressionMetadata = context.RequestServices.GetService<SptProgressionMetadataProvider>();
            var mapExfilCatalog = context.RequestServices.GetService<SptMapExfilCatalog>();
            var traderAssortOffers = context.RequestServices.GetService<SptTraderAssortOfferCatalog>();
            var hideoutCatalog = context.RequestServices.GetService<HideoutCatalogFileService>();
            var productionCatalog = context.RequestServices.GetService<HideoutProductionCatalogFileService>();

            var tree = provider.GetOrBuildTree();
            var indexState = provider.GetIndexBuildStateSnapshot();
            var payload = QuestBoardUiMetadataHelper.BuildMetaPayload(
                NyxsQuestTrackerBuildInfo.ModVersion,
                tree,
                indexState,
                mapLocale,
                traderLocale,
                traderAvatars,
                displayNameResolver,
                progressionMetadata,
                mapExfilCatalog,
                traderAssortOffers,
                hideoutCatalog,
                productionCatalog);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(payload, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/questboard/api/meta", ex);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "ui_meta_failed" });
        }
    }

    private static async Task WriteCachedImageAssetAsync(
        HttpContext context,
        QuestBoardUiMetadataHelper.AssetFileDescriptor asset)
    {
        var etag = $"\"{asset.Length:x}-{asset.LastWriteUtc.Ticks:x}\"";
        context.Response.Headers["Cache-Control"] = "public, max-age=86400, stale-while-revalidate=604800";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.LastModified = asset.LastWriteUtc.ToString("R");

        if (context.Request.Headers.IfNoneMatch.Any(value => string.Equals(value, etag, StringComparison.Ordinal)))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        context.Response.ContentType = asset.ContentType;
        context.Response.ContentLength = asset.Length;
        await context.Response.SendFileAsync(asset.FilePath, context.RequestAborted);
    }

    internal static Task WritePingAsync(HttpContext context)
    {
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new { ok = true, nowUtc = DateTime.UtcNow.ToString("O") });
    }

}
