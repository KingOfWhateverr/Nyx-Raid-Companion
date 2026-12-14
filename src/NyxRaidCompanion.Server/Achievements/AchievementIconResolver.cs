using System;
using System.IO;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Achievements;

[Injectable(InjectionType.Singleton)]
public sealed class AchievementIconResolver
{
    private readonly SptAchievementCatalog _catalog;
    private readonly ImageRouterService _imageRoutes;
    private readonly FileUtil _fileUtil;
    private readonly string? _achievementImagesDirectory;

    public AchievementIconResolver(
        SptAchievementCatalog catalog,
        ImageRouterService imageRoutes,
        FileUtil fileUtil)
        : this(catalog, imageRoutes, fileUtil, achievementImagesDirectory: null)
    {
    }

    internal AchievementIconResolver(
        SptAchievementCatalog catalog,
        ImageRouterService imageRoutes,
        FileUtil fileUtil,
        string? achievementImagesDirectory)
    {
        _catalog = catalog;
        _imageRoutes = imageRoutes;
        _fileUtil = fileUtil;
        _achievementImagesDirectory = string.IsNullOrWhiteSpace(achievementImagesDirectory) ? null : achievementImagesDirectory;
    }

    public bool TryGetIconFilePath(string? achievementId, out string? filePath)
    {
        filePath = null;
        if (!IsSafeAchievementId(achievementId))
        {
            return false;
        }

        if (!_catalog.TryGetById(achievementId!.Trim(), out var entry)
            || entry is null
            || string.IsNullOrWhiteSpace(entry.RawImageUrl))
        {
            return false;
        }

        var resolved = ResolveIconFilePath(entry.RawImageUrl);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return false;
        }

        filePath = resolved;
        return true;
    }

    public string? GetIconAssetUrl(string? achievementId, string? rawImageUrl)
    {
        if (!IsSafeAchievementId(achievementId) || string.IsNullOrWhiteSpace(rawImageUrl))
        {
            return null;
        }

        var resolved = ResolveIconFilePath(rawImageUrl);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return null;
        }

        return $"{RaidBoardRoutes.UiRoot}/assets/achievements/{Uri.EscapeDataString(achievementId!.Trim())}";
    }

    private string? ResolveIconFilePath(string rawImageUrl)
    {
        if (!ImageAssetPathResolver.TryGetFileName(rawImageUrl, out var fileName))
        {
            return null;
        }

        var routed = ImageAssetPathResolver.ResolveRoute(_imageRoutes, _fileUtil, rawImageUrl, imagesDirectory: null);
        if (routed is not null)
        {
            return routed;
        }

        var sptData = Path.Combine(AppContext.BaseDirectory, "SPT_Data");
        var directory = _achievementImagesDirectory ?? Path.Combine(sptData, "images", "achievement");
        return ImageAssetPathResolver.GetContainedImage(Path.Combine(directory, fileName),
            _achievementImagesDirectory ?? sptData);
    }

    private static bool IsSafeAchievementId(string? achievementId)
    {
        if (string.IsNullOrWhiteSpace(achievementId))
        {
            return false;
        }

        var trimmed = achievementId.Trim();
        return !trimmed.Contains("..", StringComparison.Ordinal)
            && trimmed.IndexOfAny(['/', '\\', '\0']) < 0;
    }
}
