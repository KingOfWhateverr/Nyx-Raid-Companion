using System;
using System.IO;
using System.Linq;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Prestige;

[Injectable(InjectionType.Singleton)]
public sealed class PrestigeIconResolver(TemplateTable templates)
{
    public bool TryGetIconFilePath(string? prestigeId, out string? filePath)
    {
        filePath = null;
        if (string.IsNullOrWhiteSpace(prestigeId))
        {
            return false;
        }

        var image = templates.Prestige?.Elements?
            .FirstOrDefault(t => string.Equals(t?.Id, prestigeId, StringComparison.OrdinalIgnoreCase))?.Image;
        if (string.IsNullOrWhiteSpace(image) || !ImageAssetPathResolver.TryGetFileName(image, out var name)
            || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var directory = Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "prestige");
        filePath = ImageAssetPathResolver.GetContainedImage(Path.Combine(directory, name), directory);
        return filePath is not null;
    }

    internal string? GetIconAssetUrl(string? id)
        => TryGetIconFilePath(id, out _) ? $"{RaidBoardRoutes.UiRoot}/assets/prestige/{Uri.EscapeDataString(id!)}" : null;
}
