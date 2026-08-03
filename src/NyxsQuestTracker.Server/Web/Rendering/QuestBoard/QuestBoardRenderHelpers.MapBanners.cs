using System;
using System.Collections.Generic;
using System.IO;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    private static readonly Dictionary<string, string> MapBannerBaseNameByMapId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["bigmap"] = "banner_bigmap",
            ["tarkovstreets"] = "banner_TarkovStreets",
            ["woods"] = "banner_woods",
            ["laboratory"] = "banner_laboratory",
            ["shoreline"] = "banner_shoreline",
            ["sandbox"] = "banner_Sandbox",
            ["rezervbase"] = "banner_RezervBase",
            ["lighthouse"] = "banner_lighthouse",
            ["interchange"] = "banner_interchange",
            ["labyrinth"] = "67eac0afef0822d52d09f6a5",
            [FactoryDayMapId] = "banner_factory4",
            [FactoryNightMapId] = "banner_factory4",
        };

    internal static bool TryGetMapBannerAssetUrl(string? mapId, out string? assetUrl)
    {
        assetUrl = null;

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        if (!MapBannerBaseNameByMapId.ContainsKey(normalized))
        {
            return false;
        }

        assetUrl = $"/questboard/assets/map-banner/{Uri.EscapeDataString(normalized)}";
        return true;
    }

    internal static bool TryResolveMapBannerAsset(string? mapId, out MapBannerAsset? asset)
    {
        asset = null;

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized)
            || !MapBannerBaseNameByMapId.TryGetValue(normalized, out var bannerBaseName)
            || string.IsNullOrWhiteSpace(bannerBaseName))
        {
            return false;
        }

        var bannersDir = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "banners");
        var bannerPath = ResolveFirstExistingBannerPath(bannersDir, bannerBaseName);
        if (string.IsNullOrWhiteSpace(bannerPath))
        {
            return false;
        }

        try
        {
            var file = new FileInfo(bannerPath);
            if (!file.Exists || file.Length == 0)
            {
                return false;
            }

            asset = new MapBannerAsset(
                bannerPath,
                GetImageContentType(bannerPath),
                file.Length,
                file.LastWriteTimeUtc);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveFirstExistingBannerPath(string bannersDir, string baseName)
    {
        if (string.IsNullOrWhiteSpace(bannersDir) || string.IsNullOrWhiteSpace(baseName))
        {
            return null;
        }

        try
        {
            foreach (var candidate in Directory.EnumerateFiles(bannersDir, baseName + ".*", SearchOption.TopDirectoryOnly))
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string GetImageContentType(string path)
    {
        var ext = Path.GetExtension(path)?.ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" => "image/jpeg",
            ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }

    internal sealed record MapBannerAsset(
        string FilePath,
        string ContentType,
        long Length,
        DateTime LastWriteUtc);
}
