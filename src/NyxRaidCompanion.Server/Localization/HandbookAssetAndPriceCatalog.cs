using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Localization;

public sealed record HandbookItemMetadata(string? IconFileName, double PriceRub);

[Injectable(InjectionType.Singleton)]
public sealed partial class HandbookAssetAndPriceCatalog
{
    private const string HandbookRoutePrefix = "/files/handbook/";
    private readonly object _gate = new();
    private readonly TemplateTable _templates;
    private readonly SptImageFiles _images;
    private FrozenDictionary<string, HandbookItemMetadata>? _items;

    public HandbookAssetAndPriceCatalog(TemplateTable templates, ImageRouterService imageRoutes, FileUtil fileUtil)
        : this(templates, imageRoutes, fileUtil, imagesDirectory: null)
    {
    }

    internal HandbookAssetAndPriceCatalog(
        TemplateTable templates,
        ImageRouterService imageRoutes,
        FileUtil fileUtil,
        string? imagesDirectory)
    {
        _templates = templates;
        _images = new SptImageFiles(imageRoutes, fileUtil, imagesDirectory);
    }

    private long _cacheEpoch;
    internal bool IsLoaded => Volatile.Read(ref _items) is not null;
    public long CacheEpoch => System.Threading.Interlocked.Read(ref _cacheEpoch);

    public void Invalidate()
    {
        lock (_gate)
        {
            Volatile.Write(ref _items, null);
            System.Threading.Interlocked.Increment(ref _cacheEpoch);
        }
    }

    public bool TryGetItemMetadata(string? itemTpl, [NotNullWhen(true)] out HandbookItemMetadata? metadata)
    {
        metadata = null;
        return !string.IsNullOrWhiteSpace(itemTpl) && EnsureItems().TryGetValue(itemTpl.Trim(), out metadata);
    }

    private FrozenDictionary<string, HandbookItemMetadata> EnsureItems()
    {
        var cached = Volatile.Read(ref _items);
        if (cached is not null)
        {
            return cached;
        }

        lock (_gate)
        {
            cached = Volatile.Read(ref _items);
            if (cached is not null)
            {
                return cached;
            }

            try
            {
                var built = BuildItems(_templates.Handbook);
                if (built.Count > 0)
                {
                    Volatile.Write(ref _items, built);
                }
                return built;
            }
            catch (Exception)
            {
                // SPT may still be populating the handbook.
                return FrozenDictionary<string, HandbookItemMetadata>.Empty;
            }
        }
    }

    public bool TryGetHandbookIconFilePath(string? iconFile, out string? filePath)
    {
        filePath = iconFile is not null && HandbookFileNamePattern().IsMatch(iconFile)
            ? _images.Resolve($"{HandbookRoutePrefix}{iconFile}", "handbook", iconFile)
            : null;
        return filePath is not null;
    }

    public bool TryGetHideoutIconFilePath(string? iconName, out string? filePath)
    {
        filePath = iconName is not null && HideoutFileNamePattern().IsMatch(iconName)
            ? _images.Resolve($"/files/Hideout/{Uri.EscapeDataString(iconName)}", "hideout", iconName)
            : null;
        return filePath is not null;
    }

    private static FrozenDictionary<string, HandbookItemMetadata> BuildItems(HandbookBase? handbook)
    {
        var categories = new Dictionary<MongoId, HandbookCategory>();
        var items = new Dictionary<string, HandbookItemMetadata>(StringComparer.OrdinalIgnoreCase);
        if (handbook?.Categories is not null && handbook.Items is not null)
        {
            foreach (var category in handbook.Categories)
            {
                categories[category.Id] = category;
            }

            var icons = new Dictionary<MongoId, string?>();
            foreach (var item in handbook.Items)
            {
                if (!icons.TryGetValue(item.ParentId, out var icon))
                {
                    icon = ResolveCategoryIcon(item.ParentId, categories);
                    icons[item.ParentId] = icon;
                }

                items[item.Id.ToString()] = new HandbookItemMetadata(icon, item.Price ?? 0d);
            }
        }

        return items.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static string? ResolveCategoryIcon(MongoId categoryId, Dictionary<MongoId, HandbookCategory> categories)
    {
        var visited = new HashSet<MongoId>();
        while (visited.Add(categoryId) && categories.TryGetValue(categoryId, out var category))
        {
            if (category.Icon is { } rawIcon && rawIcon.StartsWith(HandbookRoutePrefix, StringComparison.OrdinalIgnoreCase))
            {
                var fileName = rawIcon[HandbookRoutePrefix.Length..];
                if (HandbookFileNamePattern().IsMatch(fileName))
                {
                    return fileName;
                }
            }

            if (category.ParentId is not { } parentId)
            {
                break;
            }

            categoryId = parentId;
        }

        return null;
    }

    [GeneratedRegex(@"\Aicon_[a-z0-9_]+\.png\z", RegexOptions.CultureInvariant)]
    private static partial Regex HandbookFileNamePattern();

    // SPT also uses mixed-case trophy and module PNGs in the hideout directory.
    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9_ -]*\.png\z", RegexOptions.CultureInvariant)]
    private static partial Regex HideoutFileNamePattern();
}
