using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Prestige;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardUiEndpoints
{
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";
    private const string RevalidateCacheControl = "public, max-age=300, must-revalidate";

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
        if (!EntityTagHeaderValue.TryParseList(headerValues, out var candidates)
            || !EntityTagHeaderValue.TryParse(etag, out var currentTag))
        {
            return false;
        }

        return candidates.Any(candidate => candidate.Equals(EntityTagHeaderValue.Any)
            || candidate.Compare(currentTag, useStrongComparison: false));
    }

    internal static async Task WriteMapBannerAsync(HttpContext context)
    {
        var mapId = context.Request.RouteValues["bannerFile"]?.ToString();
        if (!RaidBoardUiMetadataHelper.TryResolveMapBannerAsset(mapId, out var asset, context.RequestServices.GetService<LocationTable>()) || asset is null)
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

    internal static Task WritePrestigeIconAsync(HttpContext context)
    {
        var prestigeId = context.Request.RouteValues["prestigeId"]?.ToString();
        var prestigeIcons = context.RequestServices.GetService<PrestigeIconResolver>();
        string? filePath = null;
        if (prestigeIcons is not null)
        {
            prestigeIcons.TryGetIconFilePath(prestigeId, out filePath);
        }

        return WriteResolvedImageAssetAsync(context, filePath);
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

        return WriteCachedImageAssetAsync(context, asset);
    }

    internal static async Task WriteMetaAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();
            if (provider.IsIndexBuildInProgress && !provider.HasCachedIndex)
            {
                await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(context, provider, isBuildFailure: false);
                return;
            }

            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            var resolver = context.RequestServices.GetService<SelectedPmcProfileResolver>();
            var resolved = resolver is null ? null : new SelectedPmcProfileResult(resolver.Resolve(requestedProfileId));
            var outcome = provider.TryResolveTreeForRequest(resolved, out var tree);
            if (outcome != ColdIndexOutcome.Ready || tree is null)
            {
                await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(
                    context,
                    provider,
                    isBuildFailure: outcome == ColdIndexOutcome.BuildFailed);
                return;
            }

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
            var itemTemplateCatalog = context.RequestServices.GetService<SptItemTemplateCatalog>();
            var jsonUtil = context.RequestServices.GetService<JsonUtil>();
            var storyIndex = context.RequestServices.GetService<StoryIndexProvider>()?.Get();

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
                activeSide: resolved?.Profile.Side,
                handbookCatalog: handbookCatalog,
                selectedPmc: resolved?.PmcData,
                itemTemplateCatalog: itemTemplateCatalog,
                jsonUtil: jsonUtil,
                locations: context.RequestServices.GetService<LocationTable>(),
                storyIndex: storyIndex);

            var traderConfig = context.RequestServices.GetService<TraderConfig>();
            var weatherConfig = context.RequestServices.GetService<WeatherConfig>();
            var mapBossCatalog = context.RequestServices.GetService<SptMapBossCatalog>();
            var jsonOptions = RaidBoardEndpointUtilities.JsonOptions;
            var response = (JsonObject)JsonSerializer.SerializeToNode(payload, jsonOptions)!;
            response["traderPurchasesAreFir"] = traderConfig?.PurchasesAreFoundInRaid ?? false;
            response["tarkovTimeAcceleration"] = weatherConfig?.Acceleration ?? 7;
            response["mapBossSpawns"] = JsonSerializer.SerializeToNode(mapBossCatalog?.GetBossSpawnsByMap(), jsonOptions);
            response["serverTimeUtcMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(response, jsonOptions);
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
        RaidBoardUiMetadataHelper.AssetFileDescriptor asset)
    {
        var etag = $"W/\"{asset.Length:x}-{asset.LastWriteUtc.Ticks:x}\"";
        context.Response.Headers["Cache-Control"] = RevalidateCacheControl;
        context.Response.Headers.ETag = etag;
        context.Response.Headers.LastModified = asset.LastWriteUtc.ToString("R");

        var ifNoneMatch = context.Request.Headers.IfNoneMatch;
        var notModified = ifNoneMatch.Count > 0
            ? MatchesIfNoneMatch(ifNoneMatch, etag)
            : context.Request.GetTypedHeaders().IfModifiedSince is { } since
                && asset.LastWriteUtc.Ticks / TimeSpan.TicksPerSecond <= since.UtcTicks / TimeSpan.TicksPerSecond;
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
