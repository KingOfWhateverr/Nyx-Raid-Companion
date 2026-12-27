using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutTaskProductionUnlockIndex
{
    private const int MaxCachedVariants = 16;

    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly HideoutProductionCatalogFileService _productionCatalog;
    private readonly HideoutLocaleResolver _hideoutLocale;
    private readonly SptDisplayNameResolver _displayNameResolver;

    private readonly object _gate = new();
    private readonly Dictionary<(string CatalogVersion, string LocaleCode), Dictionary<string, IReadOnlyList<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>>> _cachedVariants = new();
    private readonly List<(string CatalogVersion, string LocaleCode)> _variantLru = new(MaxCachedVariants);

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

    public IReadOnlyList<TaskRewardDto> GetRewardsForTask(string taskId, string? profileEdition = null, string? profileId = null)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return Array.Empty<TaskRewardDto>();
        }

        var cachedByTaskId = EnsureBuilt(profileId);
        if (!cachedByTaskId.TryGetValue(taskId, out var entries) || entries.Count == 0)
        {
            return Array.Empty<TaskRewardDto>();
        }

        var normalizedEdition = EditionTokenNormalizer.Normalize(profileEdition);
        var result = new List<TaskRewardDto>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (normalizedEdition.Length > 0 && entry.AllowedEditions is { Count: > 0 } allowed)
            {
                var matches = false;
                for (var j = 0; j < allowed.Count; j++)
                {
                    if (EditionTokenNormalizer.Normalize(allowed[j]).Equals(normalizedEdition, StringComparison.OrdinalIgnoreCase))
                    {
                        matches = true;
                        break;
                    }
                }

                if (!matches)
                {
                    continue;
                }
            }

            result.Add(entry.Reward);
        }

        return result;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _cachedVariants.Clear();
            _variantLru.Clear();
        }
    }

    public void Refresh(string? profileId = null)
        => _ = EnsureBuilt(profileId);

    internal bool TryGetProfileProductionOverrideVersion(string? profileId, out string catalogVersion)
        => _productionCatalog.TryGetProfileOverrideVersion(profileId, out catalogVersion);

    private Dictionary<string, IReadOnlyList<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>> EnsureBuilt(string? profileId = null)
    {
        try
        {
            var recipes = _productionCatalog.LoadRecipes(profileId, out var catalogVersion);
            var activeLocale = (_displayNameResolver?.ActiveLocaleCode ?? ServerPhraseCatalog.FallbackLocaleCode).ToLowerInvariant();
            var cacheKey = (catalogVersion, activeLocale);
            lock (_gate)
            {
                if (_cachedVariants.TryGetValue(cacheKey, out var cached))
                {
                    _variantLru.Remove(cacheKey);
                    _variantLru.Add(cacheKey);
                    return cached;
                }

                var built = BuildIndex(recipes, activeLocale);
                if (built.Count > 0)
                {
                    if (_cachedVariants.Count >= MaxCachedVariants && !_cachedVariants.ContainsKey(cacheKey))
                    {
                        if (_variantLru.Count > 0)
                        {
                            var oldest = _variantLru[0];
                            _variantLru.RemoveAt(0);
                            _cachedVariants.Remove(oldest);
                        }
                        else
                        {
                            _cachedVariants.Clear();
                        }
                    }

                    _cachedVariants[cacheKey] = built;
                    _variantLru.Remove(cacheKey);
                    _variantLru.Add(cacheKey);
                }

                return built;
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to build HideoutTaskProductionUnlockIndex: {ex}");
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private Dictionary<string, IReadOnlyList<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>> BuildIndex(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        string activeLocale)
    {
        if (recipes.Count == 0)
        {
            _logger.Warning("HideoutTaskProductionUnlockIndex: no production recipes loaded from the injected hideout table.");
            return new Dictionary<string, IReadOnlyList<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>>(StringComparer.OrdinalIgnoreCase);
        }

        var byTask = new Dictionary<string, List<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>>(StringComparer.OrdinalIgnoreCase);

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
                    list = new List<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>();
                    byTask[taskId] = list;
                }

                list.Add((reward, recipe.AllowedEditions));
            }
        }

        return byTask.ToDictionary(
            static kvp => kvp.Key,
            kvp => (IReadOnlyList<(TaskRewardDto Reward, IReadOnlyList<string>? AllowedEditions)>)kvp.Value
                .OrderBy(static x => x.Reward.Label ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static x => x.Reward.Type, StringComparer.OrdinalIgnoreCase)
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
