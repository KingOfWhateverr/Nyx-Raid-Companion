using System;
using System.Collections.Generic;
using System.IO;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    private static readonly object MapBannerGate = new();
    private static readonly Dictionary<string, string?> MapBannerDataUriByMapId = new(StringComparer.OrdinalIgnoreCase);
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

    internal static bool TryGetMapBannerDataUri(string? mapId, out string? dataUri)
    {
        dataUri = null;

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        lock (MapBannerGate)
        {
            if (MapBannerDataUriByMapId.TryGetValue(normalized, out dataUri))
            {
                return !string.IsNullOrWhiteSpace(dataUri);
            }
        }

        if (!MapBannerBaseNameByMapId.TryGetValue(normalized, out var bannerBaseName) || string.IsNullOrWhiteSpace(bannerBaseName))
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }

        var bannersDir = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "banners");
        var bannerPath = ResolveFirstExistingBannerPath(bannersDir, bannerBaseName);
        if (string.IsNullOrWhiteSpace(bannerPath))
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(bannerPath);
            if (bytes.Length == 0)
            {
                CacheMapBannerDataUri(normalized, null);
                return false;
            }

            var contentType = GetImageContentType(bannerPath);
            var base64 = Convert.ToBase64String(bytes);
            dataUri = $"data:{contentType};base64,{base64}";
            CacheMapBannerDataUri(normalized, dataUri);
            return true;
        }
        catch
        {
            CacheMapBannerDataUri(normalized, null);
            return false;
        }
    }

    private static void CacheMapBannerDataUri(string mapId, string? dataUri)
    {
        lock (MapBannerGate)
        {
            MapBannerDataUriByMapId[mapId] = dataUri;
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
}
