using System;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptGlobalLocaleDiscovery
{
    private readonly LocaleTable _locales;

    public SptGlobalLocaleDiscovery(LocaleTable locales)
    {
        _locales = locales;
    }

    public IReadOnlyList<string> DiscoverGlobalLocaleCodes()
        => _locales.Languages.Keys
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
