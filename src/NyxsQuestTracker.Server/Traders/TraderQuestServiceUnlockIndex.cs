using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Traders;

/// <summary>
/// Derives quest-linked trader service unlocks into quest reward DTOs at runtime.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class TraderQuestServiceUnlockIndex
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly TraderServiceCatalogFileService _serviceCatalog;
    private readonly TraderServiceRewardLabelResolver _serviceLabelResolver;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly SptDisplayNameResolver _displayNameResolver;

    private readonly object _gate = new();
    private Dictionary<string, IReadOnlyList<QuestRewardDto>>? _cachedByQuestId;

    public TraderQuestServiceUnlockIndex(
        ISptLogger<NyxsQuestTrackerMod> logger,
        TraderServiceCatalogFileService serviceCatalog,
        TraderServiceRewardLabelResolver serviceLabelResolver,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver)
    {
        _logger = logger;
        _serviceCatalog = serviceCatalog;
        _serviceLabelResolver = serviceLabelResolver;
        _traderLocale = traderLocale;
        _displayNameResolver = displayNameResolver;
    }

    /// <summary>
    /// Gets derived trader service unlock rewards for a quest id.
    /// </summary>
    public IReadOnlyList<QuestRewardDto> GetRewardsForQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return Array.Empty<QuestRewardDto>();
        }

        EnsureBuilt();
        if (_cachedByQuestId!.TryGetValue(questId, out var rewards))
        {
            return rewards;
        }

        return Array.Empty<QuestRewardDto>();
    }

    private void EnsureBuilt()
    {
        if (_cachedByQuestId is not null)
        {
            return;
        }

        lock (_gate)
        {
            if (_cachedByQuestId is not null)
            {
                return;
            }

            try
            {
                _cachedByQuestId = BuildIndex();
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to build TraderQuestServiceUnlockIndex: {ex}");
                _cachedByQuestId = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private Dictionary<string, IReadOnlyList<QuestRewardDto>> BuildIndex()
    {
        var services = _serviceCatalog.LoadServices(out var tradersRoot);
        if (services.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(tradersRoot))
            {
                _logger.Error("TraderQuestServiceUnlockIndex: could not locate SPT traders database root. No derived service unlocks will be shown.");
            }

            return new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var byQuest = new Dictionary<string, List<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var service in services)
        {
            if (service.CompletedQuestIds.Count == 0)
            {
                continue;
            }

            var traderName = _traderLocale.GetNickname(service.TraderId);
            var serviceLabel = _serviceLabelResolver.ResolveServiceLabel(
                service.ServiceType,
                service.ItemsToReceive,
                _displayNameResolver.ItemNameOrTpl);

            var label = $"Unlocks the {traderName} service \"{serviceLabel}\"";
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
