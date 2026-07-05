using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TraderDisplayNameResolver
{
    private readonly SptTraderCatalog _traderCatalog;

    public TraderDisplayNameResolver(SptTraderCatalog traderCatalog)
    {
        _traderCatalog = traderCatalog;
    }

    public string TraderNameOrId(string traderId)
    {
        if (string.IsNullOrWhiteSpace(traderId))
        {
            return traderId;
        }

        var id = traderId.Trim();
        return _traderCatalog.TryGetName(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : id;
    }
}
