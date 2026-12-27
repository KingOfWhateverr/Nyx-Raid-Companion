using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptGlobalLocaleDiscovery
{
    private readonly LocaleTable _locales;

    public SptGlobalLocaleDiscovery(LocaleTable locales)
    {
        _locales = locales;
    }

    public IReadOnlyList<(string Code, string Name)> DiscoverLanguages()
    {
        var languages = _locales?.Languages;
        if (languages is null || languages.Count == 0)
        {
            return Array.Empty<(string Code, string Name)>();
        }

        var byCode = new Dictionary<string, (string Code, string Name)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawCode, rawName) in languages)
        {
            if (string.IsNullOrWhiteSpace(rawCode))
            {
                continue;
            }

            var code = rawCode.Trim();
            var name = string.IsNullOrWhiteSpace(rawName) ? code : rawName.Trim();
            byCode.TryAdd(code, (code, name));
        }

        return byCode.Values
            .OrderBy(entry => entry.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> DiscoverGlobalLocaleCodes()
        => DiscoverLanguages()
            .Select(entry => entry.Code)
            .ToList();

    public bool TryResolveSupportedLocaleCode(string? input, out string localeCode)
    {
        localeCode = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        var languages = _locales?.Languages;
        if (languages is null || languages.Count == 0)
        {
            if (string.Equals(trimmed, "en", StringComparison.OrdinalIgnoreCase))
            {
                localeCode = "en";
                return true;
            }

            return false;
        }

        foreach (var rawCode in languages.Keys)
        {
            if (!string.IsNullOrWhiteSpace(rawCode)
                && string.Equals(rawCode.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                localeCode = rawCode.Trim();
                return true;
            }
        }

        return false;
    }
}
