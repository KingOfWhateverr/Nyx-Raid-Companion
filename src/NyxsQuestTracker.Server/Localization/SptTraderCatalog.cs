using System;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptTraderCatalog
{
    private readonly TradersTable _traders;

    public SptTraderCatalog(TradersTable traders)
    {
        _traders = traders;
    }

    public bool TryGetName(string traderId, out string traderName)
    {
        traderName = string.Empty;
        if (string.IsNullOrWhiteSpace(traderId) || !MongoId.IsValidMongoId(traderId))
        {
            return false;
        }

        if (!_traders.TryGetValue(new MongoId(traderId), out var trader) || trader?.Base is null)
        {
            return false;
        }

        var name = !string.IsNullOrWhiteSpace(trader.Base.Nickname)
            ? trader.Base.Nickname
            : trader.Base.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        traderName = name;
        return true;
    }
}
