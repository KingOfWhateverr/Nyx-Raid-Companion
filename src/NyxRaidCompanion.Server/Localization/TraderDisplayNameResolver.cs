using NyxRaidCompanion.Core.Traders;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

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

        if (TraderIdentityRegistry.IsPlayerSelfTrader(traderId)) return "PMC";
        var id = traderId.Trim();
        return _traderCatalog.TryGetName(id, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : id;
    }
}
