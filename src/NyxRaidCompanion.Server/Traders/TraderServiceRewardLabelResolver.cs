using System;
using System.Collections.Generic;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Traders;

[Injectable(InjectionType.Singleton)]
public sealed class TraderServiceRewardLabelResolver
{
    private static readonly Dictionary<string, string> ServicePhraseKeyByType =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CultistsAid"] = "service.cultists_aid",
            ["ExUsecLoyalty"] = "service.ex_usec_loyalty",
            ["ZryachiyAid"] = "service.zryachiy_aid",
        };

    private readonly ServerPhraseCatalog? _phraseCatalog;

    public TraderServiceRewardLabelResolver(ServerPhraseCatalog? phraseCatalog = null)
    {
        _phraseCatalog = phraseCatalog;
    }

    public string ResolveServiceLabel(string serviceType, IReadOnlyList<string>? itemsToReceive, Func<string, string> itemNameResolver)
        => ResolveServiceLabel(
            serviceType,
            itemsToReceive,
            itemNameResolver,
            _phraseCatalog?.ActiveLocaleCode ?? ServerPhraseCatalog.FallbackLocaleCode);

    public string ResolveServiceLabel(
        string serviceType,
        IReadOnlyList<string>? itemsToReceive,
        Func<string, string> itemNameResolver,
        string? localeCode)
    {
        if (!string.IsNullOrWhiteSpace(serviceType)
            && ServicePhraseKeyByType.TryGetValue(serviceType, out var phraseKey))
        {
            return ServerPhraseCatalog.Get(localeCode, phraseKey);
        }

        if (itemsToReceive is not null)
        {
            for (var i = 0; i < itemsToReceive.Count; i++)
            {
                var tpl = itemsToReceive[i];
                if (!string.IsNullOrWhiteSpace(tpl))
                {
                    var itemName = itemNameResolver(tpl);
                    if (!string.IsNullOrWhiteSpace(itemName) && !string.Equals(itemName, tpl, StringComparison.OrdinalIgnoreCase))
                    {
                        return itemName;
                    }
                }
            }
        }

        return string.IsNullOrWhiteSpace(serviceType)
            ? ServerPhraseCatalog.Get(localeCode, "service.fallback")
            : serviceType;
    }
}
