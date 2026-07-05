using System;
using System.Collections.Generic;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Traders;

/// <summary>
/// Resolves human-readable trader service labels for reward display.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class TraderServiceRewardLabelResolver
{
    private static readonly Dictionary<string, string> ServiceLabelByType =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CultistsAid"] = "Sacred Amulet",
            ["ExUsecLoyalty"] = "Rogue support",
            ["ZryachiyAid"] = "Zryachiy support",
        };

    /// <summary>
    /// Resolves a display label for a trader service.
    /// </summary>
    public string ResolveServiceLabel(string serviceType, IReadOnlyList<string>? itemsToReceive, Func<string, string> itemNameResolver)
    {
        if (!string.IsNullOrWhiteSpace(serviceType)
            && ServiceLabelByType.TryGetValue(serviceType, out var mapped)
            && !string.IsNullOrWhiteSpace(mapped))
        {
            return mapped;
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
            ? "Service"
            : serviceType;
    }
}
