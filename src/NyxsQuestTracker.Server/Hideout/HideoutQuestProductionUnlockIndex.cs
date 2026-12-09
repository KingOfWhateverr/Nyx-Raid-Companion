using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutQuestProductionUnlockIndex
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly HideoutProductionCatalogFileService _productionCatalog;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _displayNameResolver;

    private readonly object _gate = new();
    private Dictionary<string, IReadOnlyList<QuestRewardDto>>? _cachedByQuestId;
    private string _cachedCatalogVersion = string.Empty;
    private string _cachedLocaleCode = string.Empty;

    public HideoutQuestProductionUnlockIndex(
        ISptLogger<NyxsQuestTrackerMod> logger,
        HideoutProductionCatalogFileService productionCatalog,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver displayNameResolver)
    {
        _logger = logger;
        _productionCatalog = productionCatalog;
        _hideoutLocale = hideoutLocale;
        _displayNameResolver = displayNameResolver;
    }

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

    public void Invalidate()
    {
        lock (_gate)
        {
            _cachedByQuestId = null;
            _cachedCatalogVersion = string.Empty;
            _cachedLocaleCode = string.Empty;
        }
    }

    public void Refresh()
    {
        try
        {
            var recipes = _productionCatalog.LoadRecipes(out var catalogVersion);
            var activeLocale = _displayNameResolver?.ActiveLocaleCode ?? ServerPhraseCatalog.FallbackLocaleCode;
            lock (_gate)
            {
                if (_cachedByQuestId is not null
                    && string.Equals(_cachedCatalogVersion, catalogVersion, StringComparison.Ordinal)
                    && string.Equals(_cachedLocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                _cachedByQuestId = BuildIndex(recipes, activeLocale);
                _cachedCatalogVersion = catalogVersion;
                _cachedLocaleCode = activeLocale;
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to build HideoutQuestProductionUnlockIndex: {ex}");
            lock (_gate)
            {
                _cachedByQuestId = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
                _cachedCatalogVersion = string.Empty;
                _cachedLocaleCode = string.Empty;
            }
        }
    }

    private void EnsureBuilt()
    {
        if (_cachedByQuestId is not null)
        {
            return;
        }

        Refresh();
    }

    private Dictionary<string, IReadOnlyList<QuestRewardDto>> BuildIndex(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        string activeLocale)
    {
        if (recipes.Count == 0)
        {
            _logger.Warning("HideoutQuestProductionUnlockIndex: no production recipes loaded from the injected hideout table.");
            return new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var byQuest = new Dictionary<string, List<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var recipe in recipes)
        {
            if (recipe.QuestIds.Count == 0)
            {
                continue;
            }

            var label = BuildLabel(recipe, activeLocale);
            var productTpl = !string.IsNullOrWhiteSpace(recipe.EndProductTpl)
                && SPTarkov.Server.Core.Models.Common.MongoId.IsValidMongoId(recipe.EndProductTpl.Trim())
                ? recipe.EndProductTpl.Trim()
                : null;
            var reward = new QuestRewardDto("ProductionScheme", label, null, sourceItemTpl: productTpl);

            foreach (var questId in recipe.QuestIds)
            {
                if (!byQuest.TryGetValue(questId, out var list))
                {
                    list = new List<QuestRewardDto>();
                    byQuest[questId] = list;
                }

                list.Add(reward);
            }
        }

        return byQuest.ToDictionary(
            static kvp => kvp.Key,
            kvp => (IReadOnlyList<QuestRewardDto>)kvp.Value
                .OrderBy(static x => x.Label ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static x => x.Type, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            StringComparer.OrdinalIgnoreCase);
    }

    private string BuildLabel(HideoutProductionRecipeDefinition recipe, string activeLocale)
    {
        var productName = !string.IsNullOrWhiteSpace(recipe.EndProductTpl)
            ? _displayNameResolver.ItemNameOrTpl(recipe.EndProductTpl)
            : null;
        var areaName = recipe.AreaType.HasValue
            ? _hideoutLocale.GetAreaName(recipe.AreaType.Value)
            : null;

        if (!string.IsNullOrWhiteSpace(productName)
            && !string.IsNullOrWhiteSpace(areaName)
            && recipe.RequiredAreaLevel.HasValue)
        {
            return ServerPhraseCatalog.Format(activeLocale, "reward.production_unlock_full", productName, areaName, recipe.RequiredAreaLevel.Value);
        }

        if (!string.IsNullOrWhiteSpace(productName) && !string.IsNullOrWhiteSpace(areaName))
        {
            return ServerPhraseCatalog.Format(activeLocale, "reward.production_unlock_area", productName, areaName);
        }

        if (!string.IsNullOrWhiteSpace(productName))
        {
            return ServerPhraseCatalog.Format(activeLocale, "reward.production_unlock_item", productName);
        }

        return ServerPhraseCatalog.Get(activeLocale, "reward.production_unlock_fallback");
    }
}
