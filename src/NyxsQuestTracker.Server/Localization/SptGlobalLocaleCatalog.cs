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

    public SptGlobalLocaleCatalog(SptDisplayNameResolver resolver)
    {
        _resolver = resolver;
    }

    public bool TryGet(string key, out string value)
        => _resolver.TryGetGlobalLocaleValue(key, out value);
}
