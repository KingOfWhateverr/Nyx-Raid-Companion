using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Traders;

[Injectable(InjectionType.Singleton)]
public sealed class TraderTaskServiceUnlockIndex
{
    private readonly TraderServiceCatalog _serviceCatalog;
    private readonly Func<string, string> _traderNameResolver;
    private readonly Func<string, IReadOnlyList<string>, string> _serviceLabelResolver;
    private readonly Func<string> _localeCodeProvider;
    private readonly Action<string> _logError;

    private readonly object _gate = new();
    private CacheSnapshot? _cache;

    public TraderTaskServiceUnlockIndex(
        ISptLogger<NyxRaidCompanionMod> logger,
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

    internal TraderTaskServiceUnlockIndex(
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

    public IReadOnlyList<TaskRewardDto> GetRewardsForTask(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return Array.Empty<TaskRewardDto>();
        }

        var cachedByTaskId = EnsureBuilt();
        if (cachedByTaskId.TryGetValue(taskId, out var rewards))
        {
            return rewards;
        }

        return Array.Empty<TaskRewardDto>();
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            Volatile.Write(ref _cache, null);
        }
    }

    private Dictionary<string, IReadOnlyList<TaskRewardDto>> EnsureBuilt()
    {
        var activeLocale = _localeCodeProvider();
        var cached = Volatile.Read(ref _cache);
        if (cached is not null
            && string.Equals(cached.LocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
        {
            return cached.RewardsByTaskId;
        }

        lock (_gate)
        {
            activeLocale = _localeCodeProvider();
            cached = Volatile.Read(ref _cache);
            if (cached is not null
                && string.Equals(cached.LocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
            {
                return cached.RewardsByTaskId;
            }

            Dictionary<string, IReadOnlyList<TaskRewardDto>> built;
            try
            {
                built = BuildIndex(activeLocale);
            }
            catch (Exception ex)
            {
                _logError($"Failed to build TraderTaskServiceUnlockIndex: {ex}");
                built = new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
            }

            var snapshot = new CacheSnapshot(activeLocale, built);
            if (built.Count > 0)
            {
                Volatile.Write(ref _cache, snapshot);
            }
            return built;
        }
    }

    private Dictionary<string, IReadOnlyList<TaskRewardDto>> BuildIndex(string activeLocale)
    {
        var services = _serviceCatalog.LoadServices();
        if (services.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var byTask = new Dictionary<string, List<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var service in services)
        {
            if (service.CompletedTaskIds.Count == 0)
            {
                continue;
            }

            var traderName = _traderNameResolver(service.TraderId);
            var serviceLabel = _serviceLabelResolver(service.ServiceType, service.ItemsToReceive);

            var label = ServerPhraseCatalog.Format(activeLocale, "reward.trader_service_unlock", traderName, serviceLabel);
            var dto = new TaskRewardDto("TraderServiceUnlock", label, null);

            foreach (var taskId in service.CompletedTaskIds)
            {
                if (!byTask.TryGetValue(taskId, out var list))
                {
                    list = new List<TaskRewardDto>();
                    byTask[taskId] = list;
                }

                if (!list.Any(x => string.Equals(x.Type, dto.Type, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(x.Label, dto.Label, StringComparison.Ordinal)
                                   && x.Amount == dto.Amount))
                {
                    list.Add(dto);
                }
            }
        }

        var finalized = new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in byTask)
        {
            finalized[kvp.Key] = kvp.Value
                .OrderBy(static x => x.Type, StringComparer.Ordinal)
                .ThenBy(static x => x.Label ?? string.Empty, StringComparer.Ordinal)
                .ToList();
        }

        return finalized;
    }

    private sealed record CacheSnapshot(
        string LocaleCode,
        Dictionary<string, IReadOnlyList<TaskRewardDto>> RewardsByTaskId);
}
