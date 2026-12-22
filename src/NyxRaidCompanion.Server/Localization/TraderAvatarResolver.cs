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
    private readonly string? _imagesDirectory;

    public TraderAvatarResolver(
        TradersTable traders,
        ImageRouterService imageRoutes,
        FileUtil fileUtil)
        : this(traders, imageRoutes, fileUtil, imagesDirectory: null)
    {
    }

    internal TraderAvatarResolver(
        TradersTable traders,
        ImageRouterService imageRoutes,
        FileUtil fileUtil,
        string? imagesDirectory)
    {
        _traders = traders;
        _imageRoutes = imageRoutes;
        _fileUtil = fileUtil;
        _imagesDirectory = imagesDirectory;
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
        var routed = ImageAssetPathResolver.ResolveRoute(_imageRoutes, _fileUtil, avatarPath, _imagesDirectory);
        if (routed is not null || !ImageAssetPathResolver.TryGetFileName(avatarPath, out var fileName))
        {
            return routed;
        }

        var root = _imagesDirectory ?? Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images");
        return ImageAssetPathResolver.GetContainedImage(Path.Combine(root, "trader", "avatar", fileName), root);
    }
}

// Only ImageRouterService registrations can supply paths outside SPT's images tree.
// An explicit images root also constrains routed files. Disk fallbacks always check the
// relative path and reject reparse points up to the root so junctions and symlinks cannot escape it.
internal static class ImageAssetPathResolver
{
    internal static string? ResolveRoute(
        ImageRouterService imageRoutes, FileUtil fileUtil, string rawPath, string? imagesDirectory)
    {
        if (!SptImageFiles.TryUnescapeSafely(rawPath.Trim(), out var unescaped)
            || SptImageFiles.HasUnsafeRawPathToken(unescaped)
            || !SptImageFiles.IsSafeSingleFileName(Path.GetFileName(unescaped)))
        {
            return null;
        }

        try
        {
            var stripped = fileUtil.StripExtension(rawPath.Trim(), true);
            if (!SptImageFiles.TryUnescapeSafely(stripped, out var key) || string.IsNullOrWhiteSpace(key)
                || SptImageFiles.HasUnsafeRawPathToken(key))
            {
                return null;
            }

            var lowerKey = key.ToLowerInvariant();
            var routed = imageRoutes.ExistsByKey(lowerKey) ? imageRoutes.GetByKey(lowerKey) : null;
            var path = ValidateRouteFile(routed, imagesDirectory);
            if (path is null && !string.Equals(lowerKey, key, StringComparison.Ordinal) && imageRoutes.ExistsByKey(key))
            {
                path = ValidateRouteFile(imageRoutes.GetByKey(key), imagesDirectory);
            }

            return path;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    internal static bool TryGetFileName(string rawPath, out string fileName)
    {
        fileName = string.Empty;
        if (!SptImageFiles.TryUnescapeSafely(rawPath.Trim(), out var unescaped)
            || SptImageFiles.HasUnsafeRawPathToken(unescaped))
        {
            return false;
        }

        fileName = Path.GetFileName(unescaped);
        return SptImageFiles.IsSafeSingleFileName(fileName) && SptImageFiles.IsImageExtension(fileName);
    }

    private static string? ValidateRouteFile(string? path, string? imagesDirectory)
    {
        if (imagesDirectory is not null)
        {
            return GetContainedImage(path, imagesDirectory);
        }

        return GetValidatedRoutedImage(path);
    }

    internal static string? GetValidatedRoutedImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !SptImageFiles.IsImageExtension(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path, AppContext.BaseDirectory);
            if (!SptImageFiles.IsSafeSingleFileName(Path.GetFileName(fullPath)) || !File.Exists(fullPath))
            {
                return null;
            }

            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }

            if (Path.GetDirectoryName(fullPath) is { Length: > 0 } parentDir
                && (File.GetAttributes(parentDir) & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }

            return fullPath;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    internal static string? GetContainedImage(string? path, string directory)
    {
        if (string.IsNullOrWhiteSpace(path) || !SptImageFiles.IsImageExtension(path))
        {
            return null;
        }

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            var fullPath = Path.GetFullPath(path, AppContext.BaseDirectory);
            var relative = Path.GetRelativePath(root, fullPath);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || Path.IsPathRooted(relative) || !SptImageFiles.IsSafeSingleFileName(Path.GetFileName(relative))
                || !File.Exists(fullPath))
            {
                return null;
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (string? current = fullPath; current is not null; current = Path.GetDirectoryName(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return null;
                }

                if (string.Equals(current, root, comparison))
                {
                    return fullPath;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }

        return null;
    }
}
