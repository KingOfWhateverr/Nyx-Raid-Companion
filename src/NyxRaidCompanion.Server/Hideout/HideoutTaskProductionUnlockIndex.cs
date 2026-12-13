using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutTaskProductionUnlockIndex
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly HideoutProductionCatalogFileService _productionCatalog;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _displayNameResolver;

    private readonly object _gate = new();
    private Dictionary<string, IReadOnlyList<TaskRewardDto>>? _cachedByTaskId;
    private string _cachedCatalogVersion = string.Empty;
    private string _cachedLocaleCode = string.Empty;

    public HideoutTaskProductionUnlockIndex(
        ISptLogger<NyxRaidCompanionMod> logger,
        HideoutProductionCatalogFileService productionCatalog,
        HideoutLocaleResolver hideoutLocale,
        SptDisplayNameResolver displayNameResolver)
    {
        _logger = logger;
        _productionCatalog = productionCatalog;
        _hideoutLocale = hideoutLocale;
        _displayNameResolver = displayNameResolver;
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
            _cachedByTaskId = null;
            _cachedCatalogVersion = string.Empty;
            _cachedLocaleCode = string.Empty;
        }
    }

    public void Refresh()
        => _ = RefreshCore();

    private Dictionary<string, IReadOnlyList<TaskRewardDto>> EnsureBuilt()
    {
        lock (_gate)
        {
            if (_cachedByTaskId is not null)
            {
                return _cachedByTaskId;
            }
        }

        return RefreshCore();
    }

    private Dictionary<string, IReadOnlyList<TaskRewardDto>> RefreshCore()
    {
        try
        {
            var recipes = _productionCatalog.LoadRecipes(out var catalogVersion);
            var activeLocale = _displayNameResolver?.ActiveLocaleCode ?? ServerPhraseCatalog.FallbackLocaleCode;
            lock (_gate)
            {
                if (_cachedByTaskId is not null
                    && string.Equals(_cachedCatalogVersion, catalogVersion, StringComparison.Ordinal)
                    && string.Equals(_cachedLocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
                {
                    return _cachedByTaskId;
                }

                var built = BuildIndex(recipes, activeLocale);
                _cachedByTaskId = built;
                _cachedCatalogVersion = catalogVersion;
                _cachedLocaleCode = activeLocale;
                return built;
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to build HideoutTaskProductionUnlockIndex: {ex}");
            lock (_gate)
            {
                var fallback = new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
                _cachedByTaskId = fallback;
                _cachedCatalogVersion = string.Empty;
                _cachedLocaleCode = string.Empty;
                return fallback;
            }
        }
    }

    private Dictionary<string, IReadOnlyList<TaskRewardDto>> BuildIndex(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        string activeLocale)
    {
        if (recipes.Count == 0)
        {
            _logger.Warning("HideoutTaskProductionUnlockIndex: no production recipes loaded from the injected hideout table.");
            return new Dictionary<string, IReadOnlyList<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var byTask = new Dictionary<string, List<TaskRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var recipe in recipes)
        {
            if (recipe.TaskIds.Count == 0)
            {
                continue;
            }

            var label = BuildLabel(recipe, activeLocale);
            var productTpl = !string.IsNullOrWhiteSpace(recipe.EndProductTpl)
                && SPTarkov.Server.Core.Models.Common.MongoId.IsValidMongoId(recipe.EndProductTpl.Trim())
                ? recipe.EndProductTpl.Trim()
                : null;
            var reward = new TaskRewardDto("ProductionScheme", label, null, sourceItemTpl: productTpl);

            foreach (var taskId in recipe.TaskIds)
            {
                if (!byTask.TryGetValue(taskId, out var list))
                {
                    list = new List<TaskRewardDto>();
                    byTask[taskId] = list;
                }

                list.Add(reward);
            }
        }

        return byTask.ToDictionary(
            static kvp => kvp.Key,
            kvp => (IReadOnlyList<TaskRewardDto>)kvp.Value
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
