using NyxsQuestTracker.Core.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Server adapter that exposes SPT global locale entries via a small core interface.
/// </summary>
[Injectable]
public sealed class SptGlobalLocaleCatalog : IGlobalLocaleCatalog
{
    private readonly SptDisplayNameResolver _resolver;

    /// <summary>
    /// Creates a global locale catalog wrapper.
    /// </summary>
    /// <param name="resolver">Display-name resolver used to read locale entries.</param>
    public SptGlobalLocaleCatalog(SptDisplayNameResolver resolver)
    {
        _resolver = resolver;
    }

    /// <summary>
    /// Attempts to resolve a locale value by key.
    /// </summary>
    /// <param name="key">Locale key.</param>
    /// <param name="value">Resolved locale value when successful.</param>
    public bool TryGet(string key, out string value)
        => _resolver.TryGetGlobalLocaleValue(key, out value);
}
