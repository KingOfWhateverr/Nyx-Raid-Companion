using System.Collections.Generic;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class GlobalLocaleFallbackScanner
{
    private readonly SptLocaleCatalog _catalog;

    public GlobalLocaleFallbackScanner(SptLocaleCatalog catalog)
    {
        _catalog = catalog;
    }

    public string? FindFirstStringValue(string id, IReadOnlyList<string> suffixes)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmedId = id.Trim();
        foreach (var suffix in suffixes)
        {
            var key = string.IsNullOrWhiteSpace(suffix) ? trimmedId : $"{trimmedId} {suffix}";
            if (_catalog.TryGetEnglishGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}
