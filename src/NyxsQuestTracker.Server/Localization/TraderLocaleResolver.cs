using System;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Traders;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Locale-backed trader display-name resolver.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class TraderLocaleResolver
{
    private readonly IGlobalLocaleCatalog _locale;

    /// <summary>
    /// Creates a trader locale resolver.
    /// </summary>
    /// <param name="locale">Locale catalog used for trader nickname lookups.</param>
    public TraderLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    /// <summary>
    /// Resolves a trader nickname for display.
    /// </summary>
    /// <param name="traderIdOrAlias">Trader id or alias.</param>
    public string GetNickname(string? traderIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(traderIdOrAlias))
        {
            return "(Unknown trader)";
        }

        var token = traderIdOrAlias.Trim();
        var traderId = TraderIdentityRegistry.TryResolveTraderId(token) ?? token;

        if (_locale.TryGet($"{traderId} Nickname", out var nick) && !string.IsNullOrWhiteSpace(nick))
        {
            // Normalize a few special cases to match in-game/common naming.
            if (nick.Equals("caretaker", StringComparison.OrdinalIgnoreCase))
                return "Lightkeeper";
            if (nick.Equals("arena", StringComparison.OrdinalIgnoreCase))
                return "Ref";
            if (nick.Equals("БТР", StringComparison.OrdinalIgnoreCase) || nick.Equals("BTR", StringComparison.OrdinalIgnoreCase))
                return "BTR Driver";

            return nick;
        }

        // Final fallback: English hardcoded nicknames for vanilla trader ids.
        if (EnglishFallbacks.TryGetTraderNickname(traderId, out var english))
        {
            return english;
        }

        return traderId;
    }
}
