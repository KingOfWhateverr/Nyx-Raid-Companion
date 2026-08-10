using System;
using System.Collections.Generic;
using System.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TraderAvatarResolver
{
    private readonly object _gate = new();
    private readonly TradersTable _traders;
    private readonly ImageRouterService _imageRoutes;
    private readonly FileUtil _fileUtil;
    private readonly Dictionary<string, AvatarDataCacheEntry> _avatarData = new(StringComparer.OrdinalIgnoreCase);

    public TraderAvatarResolver(
        TradersTable traders,
        ImageRouterService imageRoutes,
        FileUtil fileUtil)
    {
        _traders = traders;
        _imageRoutes = imageRoutes;
        _fileUtil = fileUtil;
    }

    public bool TryGetAvatarDataUri(string? traderId, out string? dataUri)
    {
        dataUri = null;
        if (!TryGetAvatarFilePath(traderId, out var filePath) || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            var fileInfo = new FileInfo(filePath);
            lock (_gate)
            {
                if (_avatarData.TryGetValue(filePath, out var cached)
                    && cached.LastWriteUtcTicks == fileInfo.LastWriteTimeUtc.Ticks
                    && cached.Length == fileInfo.Length)
                {
                    dataUri = cached.DataUri;
                    return true;
                }
            }

            var bytes = File.ReadAllBytes(filePath);
            if (bytes.Length == 0)
            {
                return false;
            }

            var contentType = GetImageContentType(filePath);
            dataUri = $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";
            lock (_gate)
            {
                _avatarData[filePath] = new AvatarDataCacheEntry(
                    fileInfo.LastWriteTimeUtc.Ticks,
                    fileInfo.Length,
                    dataUri);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryGetAvatarFilePath(string? traderId, out string? filePath)
    {
        filePath = null;
        if (string.IsNullOrWhiteSpace(traderId) || !MongoId.IsValidMongoId(traderId))
        {
            return false;
        }

        if (!_traders.TryGetValue(new MongoId(traderId), out var trader) || trader?.Base is null)
        {
            return false;
        }

        var avatarPath = trader.Base.Avatar;
        if (string.IsNullOrWhiteSpace(avatarPath))
        {
            return false;
        }

        var resolved = ResolveAvatarFilePath(avatarPath);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return false;
        }

        filePath = resolved;
        return true;
    }

    private string? ResolveAvatarFilePath(string avatarPath)
    {
        try
        {
            var routeKey = Uri.UnescapeDataString(_fileUtil.StripExtension(avatarPath, true))
                .ToLowerInvariant();
            if (!_imageRoutes.ExistsByKey(routeKey))
            {
                return null;
            }

            var filePath = _imageRoutes.GetByKey(routeKey);
            return File.Exists(filePath) ? filePath : null;
        }
        catch
        {
            // The avatar is optional; callers already provide a fallback when the asset is unavailable.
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

    private sealed record AvatarDataCacheEntry(long LastWriteUtcTicks, long Length, string DataUri);
}
