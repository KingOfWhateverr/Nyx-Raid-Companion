using NyxsQuestTracker.Core.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Server adapter that exposes SPT global locale entries via a small core interface.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SptGlobalLocaleCatalog : IGlobalLocaleCatalog
{
    private readonly SptLocaleCatalog _catalog;

    /// <summary>
    /// Creates a global locale catalog wrapper.
    /// </summary>
    /// <param name="catalog">Locale catalog used to read locale entries.</param>
    public SptGlobalLocaleCatalog(SptLocaleCatalog catalog)
    {
        _catalog = catalog;
    }

    /// <summary>
    /// Attempts to resolve a locale value by key.
    /// </summary>
    /// <param name="key">Locale key.</param>
    /// <param name="value">Resolved locale value when successful.</param>
    public bool TryGet(string key, out string value)
        => _catalog.TryGetGlobalLocaleValue(key, out value);
}
