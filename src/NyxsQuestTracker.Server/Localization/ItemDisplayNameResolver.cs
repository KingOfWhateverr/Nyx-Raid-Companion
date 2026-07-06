using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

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

    public bool IsQuestItemTpl(string? itemTpl)
    {
        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return false;
        }

        var tpl = itemTpl.Trim();
        return tpl.Length > 0 && _itemTemplateCatalog.TryGet(tpl, out var meta) && meta.QuestItem;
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
