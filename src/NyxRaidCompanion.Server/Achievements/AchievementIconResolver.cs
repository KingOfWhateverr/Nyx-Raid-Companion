using System;
using System.IO;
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
    private readonly string _achievementImagesDirectory;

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
        _achievementImagesDirectory = string.IsNullOrWhiteSpace(achievementImagesDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "achievement")
            : achievementImagesDirectory;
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
        if (!TryUnescapeSafely(rawImageUrl.Trim(), out var unescaped)
            || string.IsNullOrWhiteSpace(unescaped)
            || HasUnsafeRawPathToken(unescaped))
        {
            return null;
        }

        var fromRoute = ResolveViaImageRouter(rawImageUrl);
        if (!string.IsNullOrWhiteSpace(fromRoute))
        {
            return fromRoute;
        }

        return ResolveViaDiskFallback(unescaped);
    }

    private string? ResolveViaImageRouter(string rawImageUrl)
    {
        try
        {
            var stripped = _fileUtil.StripExtension(rawImageUrl, true);
            if (!TryUnescapeSafely(stripped, out var routeKey) || string.IsNullOrWhiteSpace(routeKey))
            {
                return null;
            }

            if (HasUnsafeRawPathToken(routeKey))
            {
                return null;
            }

            var lowerKey = routeKey.ToLowerInvariant();
            if (_imageRoutes.ExistsByKey(lowerKey))
            {
                var path = _imageRoutes.GetByKey(lowerKey);
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    return path;
                }
            }

            if (!string.Equals(lowerKey, routeKey, StringComparison.Ordinal) && _imageRoutes.ExistsByKey(routeKey))
            {
                var path = _imageRoutes.GetByKey(routeKey);
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    return path;
                }
            }
        }
        catch
        {
            // Icon assets are optional; fall through to safe disk fallback.
        }

        return null;
    }

    private string? ResolveViaDiskFallback(string unescapedImageUrl)
    {
        try
        {
            var fileName = Path.GetFileName(unescapedImageUrl);
            if (!IsSafeSingleFileName(fileName))
            {
                return null;
            }

            var baseDirFull = Path.GetFullPath(_achievementImagesDirectory);
            var baseDirWithSep = baseDirFull.EndsWith(Path.DirectorySeparatorChar)
                ? baseDirFull
                : baseDirFull + Path.DirectorySeparatorChar;
            var candidateFull = Path.GetFullPath(Path.Combine(baseDirFull, fileName));
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!candidateFull.StartsWith(baseDirWithSep, comparison))
            {
                return null;
            }

            return File.Exists(candidateFull) ? candidateFull : null;
        }
        catch
        {
            return null;
        }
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

    private static bool HasUnsafeRawPathToken(string value)
        => value.Contains("..", StringComparison.Ordinal)
            || value.IndexOfAny(['\\', '\0']) >= 0;

    private static bool IsSafeSingleFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        if (fileName is "." or ".."
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
        {
            return false;
        }

        return fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    private static bool TryUnescapeSafely(string value, out string unescaped)
    {
        try
        {
            unescaped = Uri.UnescapeDataString(value);
            return true;
        }
        catch (UriFormatException)
        {
            unescaped = string.Empty;
            return false;
        }
    }
}
