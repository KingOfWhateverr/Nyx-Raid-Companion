using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class CustomizationDisplayNameResolver
{
    private static readonly string[] CustomizationLocaleSuffixes =
    {
        "Name",
        "ShortName",
        string.Empty,
    };

    private readonly object _gate = new();
    private readonly SptLocaleCatalog _catalog;
    private readonly GlobalLocaleFallbackScanner _fallbackScanner;
    private readonly Dictionary<string, string> _customizationNameCache = new(StringComparer.OrdinalIgnoreCase);
    private string _cachedLocaleCode = string.Empty;

    public CustomizationDisplayNameResolver(SptLocaleCatalog catalog, GlobalLocaleFallbackScanner fallbackScanner)
    {
        _catalog = catalog;
        _fallbackScanner = fallbackScanner;
    }

    public string CustomizationNameOrId(string customizationId)
    {
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            return customizationId;
        }

        var id = customizationId.Trim();
        var activeLocale = _catalog.ActiveLocaleCode;

        lock (_gate)
        {
            if (!string.Equals(_cachedLocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
            {
                _customizationNameCache.Clear();
                _cachedLocaleCode = activeLocale;
            }

            if (_customizationNameCache.TryGetValue(id, out var cached) && !string.IsNullOrWhiteSpace(cached))
            {
                return cached;
            }
        }

        var resolved = ResolveCustomizationNameFromLoadedLocale(id)
            ?? _fallbackScanner.FindFirstStringValue(id, CustomizationLocaleSuffixes)
            ?? id;

        lock (_gate)
        {
            if (string.Equals(_cachedLocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
            {
                _customizationNameCache[id] = resolved;
            }
        }

        return resolved;
    }

    private string? ResolveCustomizationNameFromLoadedLocale(string id)
    {
        if (_catalog.TryGetGlobalLocaleValue($"{id} Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (_catalog.TryGetGlobalLocaleValue($"{id} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
        {
            return shortName;
        }

        if (_catalog.TryGetGlobalLocaleValue(id, out var direct) && !string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        return null;
    }
}
