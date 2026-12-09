using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Traders;

[Injectable(InjectionType.Singleton)]
public sealed class TraderQuestServiceUnlockIndex
{
    private readonly TraderServiceCatalog _serviceCatalog;
    private readonly Func<string, string> _traderNameResolver;
    private readonly Func<string, IReadOnlyList<string>, string> _serviceLabelResolver;
    private readonly Func<string> _localeCodeProvider;
    private readonly Action<string> _logError;

    private readonly object _gate = new();
    private Dictionary<string, IReadOnlyList<QuestRewardDto>>? _cachedByQuestId;

    public TraderQuestServiceUnlockIndex(
        ISptLogger<NyxsQuestTrackerMod> logger,
        TraderServiceCatalog serviceCatalog,
        TraderServiceRewardLabelResolver serviceLabelResolver,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver,
        ServerPhraseCatalog? phraseCatalog = null)
        : this(
            serviceCatalog,
            traderLocale.GetNickname,
            (serviceType, itemsToReceive) => serviceLabelResolver.ResolveServiceLabel(
                serviceType,
                itemsToReceive,
                displayNameResolver.ItemNameOrTpl,
                phraseCatalog?.ActiveLocaleCode ?? displayNameResolver.ActiveLocaleCode),
            message => logger.Error(message),
            () => phraseCatalog?.ActiveLocaleCode ?? displayNameResolver.ActiveLocaleCode)
    {
    }

    internal TraderQuestServiceUnlockIndex(
        TraderServiceCatalog serviceCatalog,
        Func<string, string> traderNameResolver,
        Func<string, IReadOnlyList<string>, string> serviceLabelResolver,
        Action<string>? logError = null,
        Func<string>? localeCodeProvider = null)
    {
        _serviceCatalog = serviceCatalog;
        _traderNameResolver = traderNameResolver;
        _serviceLabelResolver = serviceLabelResolver;
        _logError = logError ?? (_ => { });
        _localeCodeProvider = localeCodeProvider ?? (static () => ServerPhraseCatalog.FallbackLocaleCode);
    }

    public IReadOnlyList<QuestRewardDto> GetRewardsForQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return Array.Empty<QuestRewardDto>();
        }

        var cachedByQuestId = EnsureBuilt();
        if (cachedByQuestId.TryGetValue(questId, out var rewards))
        {
            return rewards;
        }

        return Array.Empty<QuestRewardDto>();
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            Volatile.Write(ref _cachedByQuestId, null);
        }
    }

    private Dictionary<string, IReadOnlyList<QuestRewardDto>> EnsureBuilt()
    {
        var cached = Volatile.Read(ref _cachedByQuestId);
        if (cached is not null)
        {
            return cached;
        }

        lock (_gate)
        {
            cached = Volatile.Read(ref _cachedByQuestId);
            if (cached is not null)
            {
                return cached;
            }

            Dictionary<string, IReadOnlyList<QuestRewardDto>> built;
            try
            {
                built = BuildIndex();
            }
            catch (Exception ex)
            {
                _logError($"Failed to build TraderQuestServiceUnlockIndex: {ex}");
                built = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
            }

            Volatile.Write(ref _cachedByQuestId, built);
            return built;
        }
    }

    private Dictionary<string, IReadOnlyList<QuestRewardDto>> BuildIndex()
    {
        var services = _serviceCatalog.LoadServices();
        if (services.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var activeLocale = _localeCodeProvider();
        var byQuest = new Dictionary<string, List<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var service in services)
        {
            if (service.CompletedQuestIds.Count == 0)
            {
                continue;
            }

            var traderName = _traderNameResolver(service.TraderId);
            var serviceLabel = _serviceLabelResolver(service.ServiceType, service.ItemsToReceive);

            var label = ServerPhraseCatalog.Format(activeLocale, "reward.trader_service_unlock", traderName, serviceLabel);
            var dto = new QuestRewardDto("TraderServiceUnlock", label, null);

            foreach (var questId in service.CompletedQuestIds)
            {
                if (!byQuest.TryGetValue(questId, out var list))
                {
                    list = new List<QuestRewardDto>();
                    byQuest[questId] = list;
                }

                if (!list.Any(x => string.Equals(x.Type, dto.Type, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(x.Label, dto.Label, StringComparison.Ordinal)
                                   && x.Amount == dto.Amount))
                {
                    list.Add(dto);
                }
            }
        }

        var finalized = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in byQuest)
        {
            finalized[kvp.Key] = kvp.Value
                .OrderBy(static x => x.Type, StringComparer.Ordinal)
                .ThenBy(static x => x.Label ?? string.Empty, StringComparer.Ordinal)
                .ToList();
        }

        return finalized;
    }
}
