using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class ItemDisplayNameResolver
{
    private static readonly HashSet<string> SpecialRewardItemTpls = new(StringComparer.OrdinalIgnoreCase)
    {
    };

    private readonly SptLocaleCatalog _localeCatalog;
    private readonly SptItemTemplateCatalog _itemTemplateCatalog;

    public ItemDisplayNameResolver(SptLocaleCatalog localeCatalog, SptItemTemplateCatalog itemTemplateCatalog)
    {
        _localeCatalog = localeCatalog;
        _itemTemplateCatalog = itemTemplateCatalog;
    }

    public string ItemShortNameOrTpl(string itemTpl)
    {
        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return itemTpl;
        }

        var tpl = itemTpl.Trim();
        if (_localeCatalog.TryGetGlobalLocaleValue($"{tpl} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
        {
            return shortName;
        }

        if (_localeCatalog.TryGetGlobalLocaleValue($"{tpl} Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (_itemTemplateCatalog.TryGet(tpl, out var meta))
        {
            if (!string.IsNullOrWhiteSpace(meta.ShortName))
            {
                return meta.ShortName;
            }

            if (!string.IsNullOrWhiteSpace(meta.Name))
            {
                return meta.Name;
            }

            if (!string.IsNullOrWhiteSpace(meta.InternalName))
            {
                return meta.InternalName;
            }
        }

        return tpl;
    }

    public string ItemNameOrTpl(string itemTpl)
    {
        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return itemTpl;
        }

        var tpl = itemTpl.Trim();
        if (_localeCatalog.TryGetGlobalLocaleValue($"{tpl} Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (_localeCatalog.TryGetGlobalLocaleValue($"{tpl} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
        {
            return shortName;
        }

        if (_itemTemplateCatalog.TryGet(tpl, out var meta))
        {
            if (!string.IsNullOrWhiteSpace(meta.Name))
            {
                return meta.Name;
            }

            if (!string.IsNullOrWhiteSpace(meta.ShortName))
            {
                return meta.ShortName;
            }

            if (!string.IsNullOrWhiteSpace(meta.InternalName))
            {
                return meta.InternalName;
            }
        }

        return tpl;
    }

    public IReadOnlyList<string> ItemNamesOrTpls(IReadOnlyList<string> itemTpls)
    {
        if (itemTpls.Count == 0)
        {
            return [];
        }

        var labels = itemTpls.Select(ItemNameOrTpl).ToArray();
        var duplicatedLabels = labels
            .GroupBy(static label => label, StringComparer.OrdinalIgnoreCase)
            .Where(static group => group.Count() > 1)
            .Select(static group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (duplicatedLabels.Count == 0)
        {
            return labels;
        }

        for (var index = 0; index < labels.Length; index++)
        {
            if (!duplicatedLabels.Contains(labels[index]))
            {
                continue;
            }

            var tpl = itemTpls[index].Trim();
            var variant = _itemTemplateCatalog.TryGet(tpl, out var metadata)
                ? DescribeKnownVariant(metadata.InternalName)
                : null;
            variant ??= $"variant {tpl[..Math.Min(8, tpl.Length)].ToUpperInvariant()}";
            labels[index] = $"{labels[index]} — {variant}";
        }

        return labels;
    }

    public string? WeaponCategorySummaryOrNull(IReadOnlyList<string> weaponTpls)
    {
        if (weaponTpls.Count < 2)
        {
            return null;
        }

        var distinctTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categoryCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawTpl in weaponTpls)
        {
            var tpl = rawTpl?.Trim();
            if (string.IsNullOrEmpty(tpl) || !distinctTpls.Add(tpl))
            {
                continue;
            }

            if (!_itemTemplateCatalog.TryGetParentId(tpl, out var parentId))
            {
                continue;
            }

            var categoryName = ItemNameOrTpl(parentId);
            if (string.IsNullOrWhiteSpace(categoryName)
                || string.Equals(categoryName, parentId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            categoryCounts[categoryName] = categoryCounts.GetValueOrDefault(categoryName) + 1;
        }

        if (categoryCounts.Count == 0 || distinctTpls.Count < 2)
        {
            return null;
        }

        var ordered = categoryCounts
            .OrderByDescending(static kv => kv.Value)
            .ThenBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(static kv => kv.Key)
            .ToArray();

        var totalCount = distinctTpls.Count;
        var summary = ordered.Length switch
        {
            1 => ordered[0],
            2 => $"{ordered[0]} / {ordered[1]}",
            _ => $"{ordered[0]} / {ordered[1]} +{ordered.Length - 2}",
        };

        return string.Create(CultureInfo.InvariantCulture, $"{summary} ({totalCount})");
    }

    internal static string? DescribeKnownVariant(string? internalName)
    {
        if (string.IsNullOrWhiteSpace(internalName))
        {
            return null;
        }

        var normalized = internalName.Trim().ToLowerInvariant();
        if (!normalized.Contains("dogtag", StringComparison.Ordinal))
        {
            return null;
        }

        if (normalized.EndsWith("_tue", StringComparison.Ordinal))
        {
            return "The Unheard Edition";
        }

        if (normalized.EndsWith("_eod", StringComparison.Ordinal))
        {
            return "Edge of Darkness";
        }

        const string prestigeMarker = "_prestige_";
        var prestigeIndex = normalized.LastIndexOf(prestigeMarker, StringComparison.Ordinal);
        if (prestigeIndex >= 0
            && int.TryParse(normalized[(prestigeIndex + prestigeMarker.Length)..], NumberStyles.None, CultureInfo.InvariantCulture, out var prestigeLevel))
        {
            return $"Prestige {prestigeLevel}";
        }

        if (normalized.EndsWith("_bear", StringComparison.Ordinal)
            || normalized.EndsWith("_usec", StringComparison.Ordinal))
        {
            return "Standard";
        }

        return null;
    }

    public bool IsTaskItemTpl(string? itemTpl)
    {
        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return false;
        }

        var tpl = itemTpl.Trim();
        return tpl.Length > 0 && _itemTemplateCatalog.TryGet(tpl, out var meta) && meta.TaskItem;
    }

    public bool IsSpecialItemTpl(string? itemTpl)
    {
        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return false;
        }

        var tpl = itemTpl.Trim();
        return tpl.Length > 0 && SpecialRewardItemTpls.Contains(tpl);
    }
}
