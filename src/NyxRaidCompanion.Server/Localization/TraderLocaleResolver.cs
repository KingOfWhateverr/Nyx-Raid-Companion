using System;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Traders;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class TraderLocaleResolver
{
    private readonly IGlobalLocaleCatalog _locale;

    public TraderLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    public string GetNickname(string? traderIdOrAlias)
    {
        var activeLocale = _locale.ActiveLocaleCode;
        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return ServerPhraseCatalog.Get(activeLocale, "trader.unknown");
        }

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
