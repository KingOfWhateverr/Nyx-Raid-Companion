using System;
using System.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TraderAvatarResolver
{
    private readonly TradersTable _traders;
    private readonly ImageRouterService _imageRoutes;
    private readonly FileUtil _fileUtil;

    public TraderAvatarResolver(
        TradersTable traders,
        ImageRouterService imageRoutes,
        FileUtil fileUtil)
    {
        _traders = traders;
        _imageRoutes = imageRoutes;
        _fileUtil = fileUtil;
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
}
