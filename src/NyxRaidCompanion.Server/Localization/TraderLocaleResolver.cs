using System;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Traders;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TraderLocaleResolver
{
    private readonly IGlobalLocaleCatalog _locale;
    private readonly TradersTable? _traders;

    public TraderLocaleResolver(IGlobalLocaleCatalog locale, TradersTable? traders = null)
    {
        _locale = locale;
        _traders = traders;
    }

    public string GetNickname(string? traderIdOrAlias)
    {
        var activeLocale = _locale.ActiveLocaleCode;
        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return ServerPhraseCatalog.Get(activeLocale, "trader.unknown");
        }

        if (TraderIdentityRegistry.IsPlayerSelfTrader(traderIdOrAlias)) return "PMC";
        var token = traderIdOrAlias.Trim();
        var traderId = TraderIdentityRegistry.TryResolveTraderId(token) ?? token;

        if (_locale.TryGet($"{traderId} Nickname", out var nick) && !string.IsNullOrWhiteSpace(nick))
        {
            return NormalizeSpecialNickname(nick, activeLocale);
        }

        // Final fallback: English hardcoded nicknames for vanilla trader ids.
        if (EnglishFallbacks.TryGetTraderNickname(traderId, out var english))
        {
            return english;
        }

        if (_traders is not null
            && MongoId.IsValidMongoId(traderId)
            && (_traders.TryGetValue(new MongoId(traderId.ToLowerInvariant()), out var trader)
                || _traders.TryGetValue(new MongoId(traderId), out trader)))
        {
            if (!string.IsNullOrWhiteSpace(trader?.Base?.Nickname))
            {
                return NormalizeSpecialNickname(trader.Base.Nickname.Trim(), activeLocale);
            }

            if (!string.IsNullOrWhiteSpace(trader?.Base?.Name))
            {
                return trader.Base.Name.Trim();
            }
        }

        return traderId;
    }

    internal static string NormalizeSpecialNickname(string nickname, string? activeLocaleCode)
    {
        if (nickname.Equals("caretaker", StringComparison.OrdinalIgnoreCase))
        {
            return "Lightkeeper";
        }

        if (nickname.Equals("arena", StringComparison.OrdinalIgnoreCase))
        {
            return "Ref";
        }

        if (string.Equals(activeLocaleCode, ServerPhraseCatalog.FallbackLocaleCode, StringComparison.OrdinalIgnoreCase)
            && nickname.Equals("BTR", StringComparison.OrdinalIgnoreCase))
        {
            return "BTR Driver";
        }

        return nickname;
    }
}
