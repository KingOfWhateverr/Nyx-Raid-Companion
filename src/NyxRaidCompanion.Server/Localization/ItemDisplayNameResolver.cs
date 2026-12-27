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

            var categoryName = ResolveWeaponCategoryName(tpl);
            if (string.IsNullOrWhiteSpace(categoryName))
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

    private string? ResolveWeaponCategoryName(string weaponTpl)
    {
        const string machineGunParentId = "5447bed64bdc2d97278b4568";
        const string stationaryWeaponParentId = "6ae86457db4fb4804a063189";
        const string genericItemParentId = "54009119af1c881c07000029";
        const string compoundItemParentId = "566162e44bdc2d3f298b4573";

        if (!_itemTemplateCatalog.TryGetParentId(weaponTpl, out var cur) || string.IsNullOrWhiteSpace(cur))
        {
            return null;
        }

        // Walk up the parent hierarchy so unlocalized 1.0 sub-categories (SAW, LMG, StationaryWeapon)
        // resolve cleanly to their localized weapon class (e.g. Machinegun) instead of falling back to "Item".
        string? firstParentId = cur;
        for (var depth = 0; depth < 6 && !string.IsNullOrWhiteSpace(cur); depth++)
        {
            if (string.Equals(cur, stationaryWeaponParentId, StringComparison.OrdinalIgnoreCase)
                && _localeCatalog.TryGetGlobalLocaleValue($"{machineGunParentId} Name", out var mgName)
                && !string.IsNullOrWhiteSpace(mgName))
            {
                return mgName;
            }

            if (!string.Equals(cur, genericItemParentId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(cur, compoundItemParentId, StringComparison.OrdinalIgnoreCase)
                && _localeCatalog.TryGetGlobalLocaleValue($"{cur} Name", out var localized)
                && !string.IsNullOrWhiteSpace(localized)
                && !string.Equals(localized.Trim(), "Item", StringComparison.OrdinalIgnoreCase))
            {
                return localized;
            }

            if (!_itemTemplateCatalog.TryGetParentId(cur, out var next)
                || string.IsNullOrWhiteSpace(next)
                || string.Equals(next, cur, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            cur = next;
        }

        var fallback = ItemNameOrTpl(firstParentId);
        if (string.IsNullOrWhiteSpace(fallback)
            || string.Equals(fallback, firstParentId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fallback.Trim(), "Item", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return fallback;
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
