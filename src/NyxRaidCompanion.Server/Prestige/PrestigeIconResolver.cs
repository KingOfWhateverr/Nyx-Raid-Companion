using System;
using System.IO;
using System.Linq;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Prestige;

[Injectable(InjectionType.Singleton)]
public sealed class PrestigeIconResolver(TemplateTable templates, ImageRouterService? routes = null, FileUtil? files = null)
{
    private readonly string? _directory;

    internal PrestigeIconResolver(TemplateTable templates, ImageRouterService routes, FileUtil files, string directory)
        : this(templates, routes, files)
    {
        _directory = directory;
    }

    public bool TryGetIconFilePath(string? prestigeId, out string? filePath)
    {
        filePath = null;
        if (string.IsNullOrWhiteSpace(prestigeId))
        {
            return false;
        }

        var image = templates.Prestige?.Elements?
            .FirstOrDefault(t => string.Equals(t?.Id, prestigeId, StringComparison.OrdinalIgnoreCase))?.Image;
        if (!string.IsNullOrWhiteSpace(image) && routes is not null && files is not null)
        {
            filePath = ImageAssetPathResolver.ResolveRoute(routes, files, image, null);
            if (filePath is not null)
            {
                return true;
            }
        }

        if (string.IsNullOrWhiteSpace(image) || !ImageAssetPathResolver.TryGetFileName(image, out var name))
        {
            return false;
        }

        var directory = _directory ?? Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "prestige");
        filePath = ImageAssetPathResolver.GetContainedImage(Path.Combine(directory, name), directory);
        if (filePath is not null)
        {
            return true;
        }

        foreach (var extension in new[] { ".png", ".jpg", ".webp" })
        {
            filePath ??= ImageAssetPathResolver.GetContainedImage(Path.Combine(directory, Path.ChangeExtension(name, extension)), directory);
        }
        return filePath is not null;
    }

    internal string? GetIconAssetUrl(string? id)
        => TryGetIconFilePath(id, out _) ? $"{RaidBoardRoutes.UiRoot}/assets/prestige/{Uri.EscapeDataString(id!)}" : null;
}
