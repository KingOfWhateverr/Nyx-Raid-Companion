using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardUiEndpoints
{
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    internal static Task RenderRaidBoardPageAsync(HttpContext context)
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsync(EmbeddedWebAssets.RenderHtmlShell(), context.RequestAborted);
    }

    internal static Task HandleAppCssAsync(HttpContext context)
        => WriteEmbeddedAssetAsync(context, EmbeddedWebAssets.TryGetCss());

    internal static Task HandleAppJsAsync(HttpContext context)
        => WriteEmbeddedAssetAsync(context, EmbeddedWebAssets.TryGetJs());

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
        var mapId = context.Request.RouteValues["bannerFile"]?.ToString();
        if (!RaidBoardUiMetadataHelper.TryResolveMapBannerAsset(mapId, out var asset) || asset is null)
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
            !RaidBoardUiMetadataHelper.TryDescribeAssetFile(filePath, out var asset) ||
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
        var achievementId = context.Request.RouteValues["iconFile"]?.ToString();
        var achievementIcons = context.RequestServices.GetRequiredService<AchievementIconResolver>();
        if (!achievementIcons.TryGetIconFilePath(achievementId, out var filePath) ||
            !RaidBoardUiMetadataHelper.TryDescribeAssetFile(filePath, out var asset) ||
            asset is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return;
        }

        await WriteCachedImageAssetAsync(context, asset);
    }

    internal static Task WriteTaskImageAsync(HttpContext context)
    {
        var taskId = context.Request.RouteValues["taskId"]?.ToString();
        var images = context.RequestServices.GetRequiredService<TaskImageResolver>();
        images.TryGetTaskImageFilePath(taskId, out var filePath);
        return WriteResolvedImageAssetAsync(context, filePath);
    }

    internal static Task WriteHandbookIconAsync(HttpContext context)
    {
        var iconFile = context.Request.RouteValues["iconFile"]?.ToString();
        var catalog = context.RequestServices.GetRequiredService<HandbookAssetAndPriceCatalog>();
        catalog.TryGetHandbookIconFilePath(iconFile, out var filePath);
        return WriteResolvedImageAssetAsync(context, filePath);
    }

    internal static Task WriteFactionCrestAsync(HttpContext context)
    {
        var side = context.Request.RouteValues["side"]?.ToString();
        var images = context.RequestServices.GetRequiredService<TaskImageResolver>();
        images.TryGetFactionCrestFilePath(side, out var filePath);
        return WriteResolvedImageAssetAsync(context, filePath);
    }

    internal static Task WriteHideoutIconAsync(HttpContext context)
    {
        var iconName = context.Request.RouteValues["iconName"]?.ToString();
        var catalog = context.RequestServices.GetRequiredService<HandbookAssetAndPriceCatalog>();
        catalog.TryGetHideoutIconFilePath(iconName, out var filePath);
        return WriteResolvedImageAssetAsync(context, filePath);
    }

    private static Task WriteResolvedImageAssetAsync(HttpContext context, string? filePath)
    {
        if (!RaidBoardUiMetadataHelper.TryDescribeAssetFile(filePath, out var asset) || asset is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers["Cache-Control"] = "no-store";
            return Task.CompletedTask;
        }

        return WriteCachedImageAssetAsync(context, asset, immutable: true);
    }

    internal static async Task WriteMetaAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();
            var mapLocale = context.RequestServices.GetRequiredService<MapLocaleResolver>();
            var traderLocale = context.RequestServices.GetRequiredService<TraderLocaleResolver>();
            var traderAvatars = context.RequestServices.GetRequiredService<TraderAvatarResolver>();
            var displayNameResolver = context.RequestServices.GetRequiredService<SptDisplayNameResolver>();
            var progressionMetadata = context.RequestServices.GetService<SptProgressionMetadataProvider>();
            var mapExfilCatalog = context.RequestServices.GetService<SptMapExfilCatalog>();
            var traderAssortOffers = context.RequestServices.GetService<SptTraderAssortOfferCatalog>();
            var hideoutCatalog = context.RequestServices.GetService<HideoutCatalogFileService>();
            var productionCatalog = context.RequestServices.GetService<HideoutProductionCatalogFileService>();
            var handbookCatalog = context.RequestServices.GetService<HandbookAssetAndPriceCatalog>();

            var tree = provider.GetOrBuildTree();
            var indexState = provider.GetIndexBuildStateSnapshot();
            var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
                NyxRaidCompanionBuildInfo.ModVersion,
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
                productionCatalog,
                context.RequestServices.GetService<TaskKeyCatalog>(),
                handbookCatalog: handbookCatalog);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(payload, RaidBoardEndpointUtilities.JsonOptions);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "/raidboard/api/meta", ex);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "ui_meta_failed" });
        }
    }

    private static async Task WriteCachedImageAssetAsync(
        HttpContext context,
        RaidBoardUiMetadataHelper.AssetFileDescriptor asset,
        bool immutable = false)
    {
        var etag = $"\"{asset.Length:x}-{asset.LastWriteUtc.Ticks:x}\"";
        context.Response.Headers["Cache-Control"] = immutable
            ? ImmutableCacheControl
            : "public, max-age=86400, stale-while-revalidate=604800";
        context.Response.Headers.ETag = etag;
        context.Response.Headers.LastModified = asset.LastWriteUtc.ToString("R");

        var ifNoneMatch = context.Request.Headers.IfNoneMatch;
        var notModified = immutable
            ? MatchesIfNoneMatch(ifNoneMatch, etag)
                || (ifNoneMatch.Count == 0 && context.Request.GetTypedHeaders().IfModifiedSince is { } since
                    && (asset.LastWriteUtc - since.UtcDateTime).TotalSeconds < 1)
            : ifNoneMatch.Any(value => string.Equals(value, etag, StringComparison.Ordinal));
        if (notModified)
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
