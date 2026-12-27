using System;
using System.IO;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TaskImageResolver
{
    private const string TaskRoutePrefix = "/files/quest/icon/";
    private readonly TemplateTable _templates;
    private readonly ImageRouterService _imageRoutes;
    private readonly FileUtil _fileUtil;
    private readonly string? _imagesDirectory;
    private readonly SptImageFiles _images;

    public TaskImageResolver(TemplateTable templates, ImageRouterService imageRoutes, FileUtil fileUtil)
        : this(templates, imageRoutes, fileUtil, imagesDirectory: null)
    {
    }

    internal TaskImageResolver(
        TemplateTable templates,
        ImageRouterService imageRoutes,
        FileUtil fileUtil,
        string? imagesDirectory)
    {
        _templates = templates;
        _imageRoutes = imageRoutes;
        _fileUtil = fileUtil;
        _imagesDirectory = imagesDirectory;
        _images = new SptImageFiles(imageRoutes, fileUtil, imagesDirectory);
    }

    public bool TryGetTaskImageFilePath(string? taskId, out string? filePath)
    {
        filePath = null;
        var id = taskId?.Trim();
        if (string.IsNullOrEmpty(id) || !MongoId.IsValidMongoId(id)
            || !_templates.Quests.TryGetValue(new MongoId(id.ToLowerInvariant()), out var task)
            || string.IsNullOrWhiteSpace(task?.Image))
        {
            return false;
        }

        var rawImage = task.Image.Trim();
        if (!SptImageFiles.TryUnescapeSafely(rawImage, out var unescaped)
            || SptImageFiles.HasUnsafeRawPathToken(unescaped)
            || !unescaped.StartsWith(TaskRoutePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var fileName = unescaped[TaskRoutePrefix.Length..];
        if (!SptImageFiles.IsSafeRelativeImagePath(fileName))
        {
            return false;
        }

        var directory = Path.Combine("quest", "icon");
        filePath = ImageAssetPathResolver.ResolveRoute(_imageRoutes, _fileUtil, rawImage, _imagesDirectory);
        if (filePath is null && SptImageFiles.IsSafeSingleFileName(fileName) && SptImageFiles.IsImageExtension(fileName))
        {
            filePath = _images.GetDiskFile(directory, fileName);
            if (filePath is null)
            {
                // Some SPT task records still point to the previous extension of the bundled image.
                var alternateExtension = Path.GetExtension(fileName).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => ".png",
                    ".png" => ".jpg",
                    _ => null,
                };
                if (alternateExtension is not null)
                {
                    filePath = _images.GetDiskFile(directory, Path.ChangeExtension(fileName, alternateExtension));
                }
            }
        }

        return filePath is not null;
    }

    public string? GetTaskImageAssetUrl(string? taskId)
        => TryGetTaskImageFilePath(taskId, out _)
            ? $"{RaidBoardRoutes.UiRoot}/assets/tasks/{Uri.EscapeDataString(taskId!.Trim())}"
            : null;

    public bool TryGetFactionCrestFilePath(string? side, out string? filePath)
    {
        var fileName = side?.Trim().ToLowerInvariant() switch
        {
            "usec" => "side_usec.png",
            "bear" => "side_bear.png",
            _ => null,
        };

        filePath = fileName is null
            ? null
            : _images.Resolve($"/files/launcher/{fileName}", "launcher", fileName, preferDisk: true);
        return filePath is not null;
    }
}

// ImageRouterService supplies registered paths, but task images follow the same rules as
// local files. Both must resolve to a single filename relative to the asset directory.
internal sealed class SptImageFiles(ImageRouterService imageRoutes, FileUtil fileUtil, string? imagesDirectory)
{
    private readonly string _imagesDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
        imagesDirectory ?? Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images")));

    internal string? Resolve(string rawImage, string directory, string fileName, bool preferDisk = false)
    {
        var assetDirectory = Path.Combine(_imagesDirectory, directory);
        var diskPath = Path.Combine(assetDirectory, fileName);
        return preferDisk
            ? GetContainedFile(diskPath, assetDirectory) ?? ResolveViaImageRouter(rawImage, assetDirectory)
            : ResolveViaImageRouter(rawImage, assetDirectory) ?? GetContainedFile(diskPath, assetDirectory);
    }

    internal string? GetDiskFile(string directory, string fileName)
    {
        var assetDirectory = Path.Combine(_imagesDirectory, directory);
        return GetContainedFile(Path.Combine(assetDirectory, fileName), assetDirectory);
    }

    private string? ResolveViaImageRouter(string rawImage, string assetDirectory)
    {
        var stripped = fileUtil.StripExtension(rawImage, true);
        if (!TryUnescapeSafely(stripped, out var routeKey) || string.IsNullOrWhiteSpace(routeKey)
            || HasUnsafeRawPathToken(routeKey))
        {
            return null;
        }

        var lowerKey = routeKey.ToLowerInvariant();
        var path = imageRoutes.ExistsByKey(lowerKey)
            ? GetContainedFile(imageRoutes.GetByKey(lowerKey), assetDirectory)
            : null;
        if (path is null && !string.Equals(lowerKey, routeKey, StringComparison.Ordinal) && imageRoutes.ExistsByKey(routeKey))
        {
            path = GetContainedFile(imageRoutes.GetByKey(routeKey), assetDirectory);
        }

        return path;
    }

    private string? GetContainedFile(string? path, string assetDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path, AppContext.BaseDirectory);
            var relativeToAssets = Path.GetRelativePath(assetDirectory, fullPath);
            if (!IsSafeSingleFileName(relativeToAssets) || !IsImageExtension(relativeToAssets) || !File.Exists(fullPath))
            {
                return null;
            }

            // Check every ancestor through the SPT images root. A symlink or junction can bypass lexical containment.
            var current = fullPath;
            while (true)
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return null;
                }

                if (string.Equals(current, _imagesDirectory, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                {
                    return fullPath;
                }

                var parent = Path.GetDirectoryName(current);
                if (parent is null)
                {
                    return null;
                }

                current = parent;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    internal static bool IsImageExtension(string fileName)
        => Path.GetExtension(fileName).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp";

    internal static bool HasUnsafeRawPathToken(string value)
        => value.Contains("..", StringComparison.Ordinal) || value.IndexOfAny(['\\', '\0', '%']) >= 0;

    internal static bool IsSafeSingleFileName(string fileName)
        => !string.IsNullOrWhiteSpace(fileName)
            && fileName is not "." and not ".."
            && !HasUnsafeRawPathToken(fileName)
            && fileName.IndexOfAny(['/', ':']) < 0
            && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    internal static bool IsSafeRelativeImagePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || HasUnsafeRawPathToken(relativePath))
        {
            return false;
        }

        if (relativePath.StartsWith('/') || relativePath.EndsWith('/'))
        {
            return false;
        }

        var segments = relativePath.Split('/');
        if (segments.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < segments.Length; i++)
        {
            if (!IsSafeSingleFileName(segments[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool TryUnescapeSafely(string value, out string unescaped)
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
