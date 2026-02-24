using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;


/// <summary>
/// Resolves trader avatar image paths/data URIs from SPT trader database files.
/// </summary>
[Injectable]
public sealed class TraderAvatarResolver
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string?> AvatarByTraderId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string?> DataUriByTraderId = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Attempts to resolve a trader avatar as a data URI.
    /// </summary>
    /// <param name="traderId">Trader id.</param>
    /// <param name="dataUri">Data URI when successful.</param>
    public bool TryGetAvatarDataUri(string? traderId, out string? dataUri)
    {
        dataUri = null;
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return false;
        }

        lock (Gate)
        {
            if (DataUriByTraderId.TryGetValue(traderId, out dataUri))
            {
                return !string.IsNullOrWhiteSpace(dataUri);
            }
        }

        if (!TryGetAvatarFilePath(traderId, out var filePath) || string.IsNullOrWhiteSpace(filePath))
        {
            CacheDataUri(traderId, null);
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            if (bytes.Length == 0)
            {
                CacheDataUri(traderId, null);
                return false;
            }

            var contentType = GetImageContentType(filePath);
            var base64 = Convert.ToBase64String(bytes);
            dataUri = $"data:{contentType};base64,{base64}";
            CacheDataUri(traderId, dataUri);
            return true;
        }
        catch
        {
            CacheDataUri(traderId, null);
            return false;
        }
    }

    /// <summary>
    /// Attempts to resolve a trader avatar file path.
    /// </summary>
    /// <param name="traderId">Trader id.</param>
    /// <param name="filePath">Avatar file path when successful.</param>
    public bool TryGetAvatarFilePath(string? traderId, out string? filePath)
    {
        filePath = null;
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return false;
        }

        lock (Gate)
        {
            if (AvatarByTraderId.TryGetValue(traderId, out filePath))
            {
                return !string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath);
            }
        }

        foreach (var dbRoot in EnumerateDatabaseRoots())
        {
            var traderDir = Path.Combine(dbRoot, "traders", traderId);
            var baseJson = Path.Combine(traderDir, "base.json");
            if (!File.Exists(baseJson))
            {
                continue;
            }

            var avatar = TryReadAvatarPath(baseJson);
            if (string.IsNullOrWhiteSpace(avatar))
            {
                continue;
            }

            var resolved = ResolveAvatarFilePath(dbRoot, avatar);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                Cache(traderId, resolved);
                filePath = resolved;
                return true;
            }
        }

        Cache(traderId, null);
        return false;
    }

    private static void Cache(string traderId, string? filePath)
    {
        lock (Gate)
        {
            AvatarByTraderId[traderId] = filePath;
        }
    }

    private static void CacheDataUri(string traderId, string? dataUri)
    {
        lock (Gate)
        {
            DataUriByTraderId[traderId] = dataUri;
        }
    }

    private static string? TryReadAvatarPath(string baseJson)
    {
        try
        {
            using var fs = File.OpenRead(baseJson);
            using var doc = JsonDocument.Parse(fs);

            if (doc.RootElement.TryGetProperty("avatar", out var avatar) && avatar.ValueKind == JsonValueKind.String)
            {
                return avatar.GetString();
            }

            if (doc.RootElement.TryGetProperty("base", out var b) &&
                b.ValueKind == JsonValueKind.Object &&
                b.TryGetProperty("avatar", out avatar) &&
                avatar.ValueKind == JsonValueKind.String)
            {
                return avatar.GetString();
            }
        }
        catch
        {
            // Ignore parse errors and fall back to default avatar handling.
        }

        return null;
    }

    private static string? ResolveAvatarFilePath(string dbRoot, string avatarPath)
    {
        var fileName = Path.GetFileName(avatarPath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var imagesRoot = GetImagesRoot(dbRoot);
        if (string.IsNullOrWhiteSpace(imagesRoot))
        {
            return null;
        }

        var candidate = Path.Combine(imagesRoot, fileName);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var baseName = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            return null;
        }

        try
        {
            var matches = Directory.EnumerateFiles(imagesRoot, baseName + ".*", SearchOption.TopDirectoryOnly);
            foreach (var match in matches)
            {
                if (File.Exists(match))
                {
                    return match;
                }
            }
        }
        catch
        {
            // Ignore directory enumeration errors.
        }

        return null;
    }

    private static string? GetImagesRoot(string dbRoot)
    {
        if (string.IsNullOrWhiteSpace(dbRoot))
        {
            return null;
        }

        var parent = Directory.GetParent(dbRoot);
        if (parent is null)
        {
            return null;
        }

        return Path.Combine(parent.FullName, "images", "trader", "avatar");
    }

    private static IEnumerable<string> EnumerateDatabaseRoots()
    {
        var root = AppContext.BaseDirectory;

        yield return Path.Combine(root, "SPT_Data", "database");
        yield return Path.Combine(root, "Aki_Data", "Server", "database");
        yield return Path.Combine(root, "SPT_Data", "Server", "database");
        yield return Path.Combine(root, "database");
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
