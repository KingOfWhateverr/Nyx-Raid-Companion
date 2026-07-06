using NyxsQuestTracker.Core.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptGlobalLocaleCatalog : IGlobalLocaleCatalog
{
    private readonly SptLocaleCatalog _catalog;

    public SptGlobalLocaleCatalog(SptLocaleCatalog catalog)
    {
        _catalog = catalog;
    }

    public bool TryGet(string key, out string value)
        => _catalog.TryGetGlobalLocaleValue(key, out value);
}
