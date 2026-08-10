using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Traders;

[Injectable(InjectionType.Singleton)]
public sealed class TraderServiceCatalog
{
    private readonly TradersTable _traders;

    public TraderServiceCatalog(TradersTable traders)
    {
        _traders = traders;
    }

    public IReadOnlyList<TraderServiceDefinition> LoadServices()
    {
        var results = new List<TraderServiceDefinition>();

        foreach (var (tableTraderId, trader) in _traders)
        {
            if (trader is null)
            {
                continue;
            }

            var traderId = tableTraderId.ToString();
            if (string.IsNullOrWhiteSpace(traderId))
            {
                traderId = trader.Base?.Id.ToString();
            }

            if (string.IsNullOrWhiteSpace(traderId))
            {
                continue;
            }

            foreach (var service in trader.Services ?? [])
            {
                if (service?.ServiceType is not { } serviceType)
                {
                    continue;
                }

                var completedQuests = (service.Requirements?.CompletedQuests ?? [])
                    .Where(static questId => !string.IsNullOrWhiteSpace(questId))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static questId => questId, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                var itemsToReceive = (service.ItemsToReceive ?? [])
                    .Where(static itemTpl => !string.IsNullOrWhiteSpace(itemTpl))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static itemTpl => itemTpl, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                results.Add(new TraderServiceDefinition(
                    TraderId: traderId,
                    ServiceType: serviceType.ToString(),
                    CompletedQuestIds: completedQuests,
                    ItemsToReceive: itemsToReceive));
            }
        }

        return results
            .OrderBy(static service => service.TraderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static service => service.ServiceType, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed record TraderServiceDefinition(
    string TraderId,
    string ServiceType,
    IReadOnlyList<string> CompletedQuestIds,
    IReadOnlyList<string> ItemsToReceive);
