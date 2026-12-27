using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

namespace NyxRaidCompanion.Server.Items;

// Combine the selected PMC's inventory with task and hideout requirements.
// Even within the polling window, a side or tree change can alter which items count.
[Injectable(InjectionType.Scoped)]
public sealed class ProfileRequiredItemInventorySnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private const string RubTemplateId = "5449016a4bdc2d6f028b456f";
    private const string UsdTemplateId = "5696686a4bdc2da3298b456a";
    private const string EurTemplateId = "569668774bdc2da2298b4568";
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);
    private static readonly Lazy<JsonUtil> s_fallbackJsonUtil = new(
        static () => new JsonUtil([new SptJsonConverterRegistrator()]));
    private static readonly object StaticTemplateCacheGate = new();
    private static readonly List<StaticTemplateCacheEntry> s_staticTemplateCache = [];

    private readonly SaveServer? _saveServer;
    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly TaskIndexProvider _taskIndexProvider;
    private readonly ProfileInventoryCounter _inventoryCounter;
    private readonly HideoutCatalogFileService _hideoutCatalog;
    private readonly RaidBoardSnapshotCache _snapshotCache;
    private readonly SptItemTemplateCatalog? _itemTemplateCatalog;
    private readonly JsonUtil? _jsonUtil;
    private readonly SptDisplayNameResolver? _displayNameResolver;
    private readonly PmcLoadoutSnapshotExtractor _loadoutExtractor;
    private readonly HideoutProductionCatalogFileService? _productionCatalog;
    private readonly TaskKeyCatalog? _taskKeyCatalog;
    private readonly SptMapExfilCatalog? _mapExfilCatalog;
    private readonly SptTraderAssortOfferCatalog? _traderAssortOffers;
    private readonly StoryIndexProvider? _storyIndexProvider;

    public ProfileRequiredItemInventorySnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        TaskIndexProvider taskIndexProvider,
        ProfileInventoryCounter inventoryCounter,
        HideoutCatalogFileService hideoutCatalog,
        RaidBoardSnapshotCache snapshotCache,
        SptItemTemplateCatalog? itemTemplateCatalog = null,
        JsonUtil? jsonUtil = null,
        SptDisplayNameResolver? displayNameResolver = null,
        PmcLoadoutSnapshotExtractor? loadoutExtractor = null,
        HideoutProductionCatalogFileService? productionCatalog = null,
        TaskKeyCatalog? taskKeyCatalog = null,
        SptMapExfilCatalog? mapExfilCatalog = null,
        SptTraderAssortOfferCatalog? traderAssortOffers = null,
        SaveServer? saveServer = null,
        StoryIndexProvider? storyIndexProvider = null)
    {
        _saveServer = saveServer;
        _profileResolver = profileResolver;
        _taskIndexProvider = taskIndexProvider;
        _inventoryCounter = inventoryCounter;
        _hideoutCatalog = hideoutCatalog;
        _snapshotCache = snapshotCache;
        _itemTemplateCatalog = itemTemplateCatalog;
        _jsonUtil = jsonUtil;
        _displayNameResolver = displayNameResolver;
        _loadoutExtractor = loadoutExtractor ?? new PmcLoadoutSnapshotExtractor();
        _productionCatalog = productionCatalog;
        _taskKeyCatalog = taskKeyCatalog;
        _mapExfilCatalog = mapExfilCatalog;
        _traderAssortOffers = traderAssortOffers;
        _storyIndexProvider = storyIndexProvider;
    }

    internal static void InvalidateStaticCache()
    {
        lock (StaticTemplateCacheGate)
        {
            s_staticTemplateCache.Clear();
        }
    }

    public RequiredItemInventoryVersionResponseDto BuildVersion(string? requestedProfileId = null)
        => BuildVersion(PrepareSnapshot(requestedProfileId));

    public RequiredItemInventoryResponseDto Build(string? requestedProfileId = null)
        => Build(PrepareSnapshot(requestedProfileId));

    internal RequiredItemInventoryVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved, tree));

    internal PreparedRequiredItemInventorySnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    internal PreparedRequiredItemInventorySnapshot PrepareSnapshot(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto? tree)
    {
        var effectiveTree = tree ?? _taskIndexProvider.GetOrBuildTree(resolved);
        var localeCode = _displayNameResolver?.ActiveLocaleCode ?? ServerPhraseCatalog.FallbackLocaleCode;
        var currentProductionVersion = string.Empty;
        if (_productionCatalog is not null)
        {
            _ = _productionCatalog.LoadRecipes(resolved.ProfileId, out currentProductionVersion);
        }

        var currentStockRevision = _traderAssortOffers?.StockRevision;
        return _snapshotCache.GetOrCreate(
            $"required-items:{localeCode}",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => LiveProfileSnapshotRetry.Run(() => PrepareSnapshotCore(resolved, effectiveTree, localeCode)),
            cached => string.Equals(cached.Version.Profile.Side, resolved.Profile.Side, StringComparison.OrdinalIgnoreCase)
                && string.Equals(cached.Version.IndexVersion, effectiveTree.IndexVersion, StringComparison.Ordinal)
                && string.Equals(cached.ProductionCatalogVersion, currentProductionVersion, StringComparison.Ordinal)
                && cached.TraderStockRevision == currentStockRevision);
    }

    private PreparedRequiredItemInventorySnapshot PrepareSnapshotCore(SelectedPmcProfileResult resolved, TaskTreeIndexResponseDto tree, string localeCode)
    {
        var pmc = resolved.PmcData;
        var hideoutAreas = _hideoutCatalog.LoadAreas(out var hideoutCatalogVersion);
        var productionCatalogVersion = string.Empty;
        var productionRecipes = _productionCatalog is not null
            ? _productionCatalog.LoadRecipes(resolved.ProfileId, out productionCatalogVersion)
            : Array.Empty<HideoutProductionRecipeDefinition>();

        var keyTemplateIds = _taskKeyCatalog?.GetAllKeyTemplateIds();
        var storyIndex = _storyIndexProvider?.Get();
        var templates = GetOrBuildStaticTemplates(
            tree,
            hideoutAreas,
            hideoutCatalogVersion,
            productionRecipes,
            productionCatalogVersion,
            keyTemplateIds,
            _taskKeyCatalog?.Version ?? string.Empty,
            storyIndex);
        var relevantTemplateIds = ResolveRelevantTemplateIds(templates.TemplateIds, pmc, _jsonUtil, productionRecipes);
        if (_traderAssortOffers is not null && relevantTemplateIds is HashSet<string> expanded)
        {
            var extra = expanded.Where(id => !templates.TemplateIds.Contains(id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            AddBarterCostTemplateIds(expanded, _traderAssortOffers.GetOffersByTemplateIds(extra), _itemTemplateCatalog);
        }

        var inventory = resolved.GetInventory();
        var (loadout, equippedItemIds) = _loadoutExtractor.ExtractWithEquippedIds(inventory, _displayNameResolver);
        var stacks = _inventoryCounter.CountRelevantItems(
            inventory,
            relevantTemplateIds,
            _itemTemplateCatalog,
            equippedItemIds);

        var combinedKeyTpls = templates.TrackedKeyTemplateIds;
        var ownedKeys = combinedKeyTpls.Count > 0
            ? OwnedKeyStatusExtractor.Extract(inventory, combinedKeyTpls, _itemTemplateCatalog)
            : Array.Empty<OwnedKeyStatusDto>();

        var requiredCategoryIds = templates.RequiredCategoryIds;
        var names = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var categoryCounts = requiredCategoryIds.Count > 0 && _itemTemplateCatalog is not null
            ? CountRequiredCategories(inventory, requiredCategoryIds, _itemTemplateCatalog, names, _displayNameResolver)
            : null;

        var cashBalances = ExtractCashBalances(inventory);
        var details = new InventoryDetails(
            ReadScavItems(resolved.ProfileId, relevantTemplateIds),
            names,
            ReadWeaponDurabilities(inventory, relevantTemplateIds));

        var profile = resolved.Profile;
        var version = new RequiredItemInventoryVersionResponseDto(
            ApiVersion,
            tree.IndexVersion,
            ComputeItemsVersion(profile, tree.IndexVersion, relevantTemplateIds, stacks, categoryCounts, loadout, ownedKeys, cashBalances, details, localeCode),
            DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            profile,
            relevantTemplateIds.Count);

        return new PreparedRequiredItemInventorySnapshot(
            version,
            stacks,
            categoryCounts,
            loadout,
            ownedKeys,
            cashBalances,
            details,
            productionCatalogVersion,
            _traderAssortOffers?.StockRevision);
    }

    internal static RequiredItemInventoryVersionResponseDto BuildVersion(
        PreparedRequiredItemInventorySnapshot prepared)
        => prepared.Version;

    internal static RequiredItemInventoryResponseDto Build(PreparedRequiredItemInventorySnapshot prepared)
        => new(
            prepared.Version.ApiVersion,
            prepared.Version.IndexVersion,
            prepared.Version.ItemsVersion,
            prepared.Version.GeneratedAtUtc,
            prepared.Version.Profile,
            prepared.Version.TrackedTemplateCount,
            prepared.Stacks,
            prepared.CategoryCounts,
            prepared.Loadout,
            prepared.OwnedKeys,
            prepared.CashBalances,
            prepared.Details?.ScavItems,
            prepared.Details?.CategoryMatchedItemNames,
            prepared.Details?.StashWeaponDurabilities);

    internal static RequiredItemInventoryUnchangedResponseDto BuildUnchanged(
        RequiredItemInventoryVersionResponseDto version)
        => new(
            version.ApiVersion,
            version.IndexVersion,
            version.ItemsVersion,
            version.GeneratedAtUtc,
            Unchanged: true,
            version.Profile,
            version.TrackedTemplateCount);

    internal static IReadOnlySet<string> ExtractRelevantTemplateIds(TaskTreeIndexResponseDto tree)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tree.Traders.SelectMany(static trader => trader.Tasks))
        {
            AddRelevantTemplateIds(task.Objectives, result);
        }

        return result;
    }

    internal static void AddRelevantTemplateIds(
        IReadOnlyList<TaskConditionNodeDto>? objectives,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (objectives is null || objectives.Count == 0)
        {
            return;
        }

        var stack = new Stack<TaskConditionNodeDto>(objectives);
        while (stack.Count > 0)
        {
            var objective = stack.Pop();
            if (objective.RequiredItems is { Count: > 0 })
            {
                foreach (var requirement in objective.RequiredItems)
                {
                    if (requirement.IsTaskItem == true)
                    {
                        continue;
                    }

                    AddNormalizedTemplateIds(requirement.TargetItemTpls, result);
                }
            }

            foreach (var tpl in EnumerateRaidConstraintTemplateIds(objective.RaidConstraints))
            {
                result.Add(tpl);
            }

            if (objective.WeaponAssembly is { } weaponAssembly)
            {
                AddNormalizedTemplateIds(weaponAssembly.TargetItemTpls, result);
                AddNormalizedTemplateIds(weaponAssembly.ContainsItemTpls, result);
            }

            if (objective.Children is not { Count: > 0 })
            {
                continue;
            }

            foreach (var child in objective.Children)
            {
                stack.Push(child);
            }
        }
    }

    internal static IEnumerable<string> EnumerateRaidConstraintTemplateIds(TaskRaidConstraintsDto? constraints)
    {
        if (constraints is null)
        {
            return [];
        }

        var maxPerField = Traders.SptTraderAssortOfferCatalog.MaxTrackedConstraintTplsPerGroup;
        IEnumerable<string> weapons = constraints.WeaponTpls is { Count: > 0 } w && w.Count <= maxPerField
            ? w
            : [];
        IEnumerable<string> weaponMods = FlattenGroupsWithinLimit(constraints.WeaponModGroups, maxPerField);
        IEnumerable<string> equipment = FlattenGroupsWithinLimit(constraints.EquipmentGroups, maxPerField);

        return weapons
            .Concat(weaponMods)
            .Concat(equipment)
            .Where(static tpl => !string.IsNullOrWhiteSpace(tpl))
            .Select(static tpl => tpl.Trim());
    }

    private static IEnumerable<string> FlattenGroupsWithinLimit(
        IReadOnlyList<IReadOnlyList<string>>? groups,
        int maxTotal)
    {
        if (groups is not { Count: > 0 })
        {
            return [];
        }

        var total = 0;
        for (var i = 0; i < groups.Count; i++)
        {
            total += groups[i]?.Count ?? 0;
            if (total > maxTotal)
            {
                return [];
            }
        }

        return groups.SelectMany(static group => group ?? []);
    }

    internal static void AddExfilTemplateIds(
        ISet<string> templateIds, TaskTreeIndexResponseDto tree, SptMapExfilCatalog? catalog)
    {
        if (catalog is null)
        {
            return;
        }

        var mapIds = new HashSet<string>(MapIdentityRegistry.CanonicalIdsInUiOrder, StringComparer.OrdinalIgnoreCase);
        foreach (var task in tree.Traders.SelectMany(static trader => trader.Tasks))
        {
            var nodes = new Stack<TaskConditionNodeDto>(task.Objectives ?? []);
            while (nodes.TryPop(out var node))
            {
                if (node.Map is { } map)
                {
                    AddNormalizedTemplateIds(map.Ids, mapIds);
                    if (!string.IsNullOrWhiteSpace(map.Id))
                    {
                        mapIds.Add(map.Id.Trim());
                    }
                }

                foreach (var child in node.Children ?? [])
                {
                    nodes.Push(child);
                }
            }
        }

        foreach (var mapId in mapIds)
        {
            foreach (var exfil in catalog.GetExfilsForMap(mapId))
            {
                if (!string.IsNullOrWhiteSpace(exfil.RequiredItemTpl))
                {
                    templateIds.Add(exfil.RequiredItemTpl.Trim());
                }

                if (exfil.Requirements is { Count: > 0 })
                {
                    foreach (var req in exfil.Requirements)
                    {
                        if (!string.IsNullOrWhiteSpace(req.RequiredItemTpl))
                        {
                            templateIds.Add(req.RequiredItemTpl.Trim());
                        }
                    }
                }
            }
        }
    }

    internal static void AddBarterCostTemplateIds(
        ISet<string> templateIds,
        IReadOnlyDictionary<string, IReadOnlyList<TraderItemOfferDto>> offers,
        SptItemTemplateCatalog? itemTemplateCatalog = null)
    {
        foreach (var offer in offers.Values.SelectMany(static group => group).Where(static offer => offer.IsBarter))
        {
            foreach (var cost in offer.Costs)
            {
                if (string.IsNullOrWhiteSpace(cost.TemplateId))
                {
                    continue;
                }

                var trimmed = cost.TemplateId.Trim();
                var descendants = itemTemplateCatalog?.GetConcreteDescendantTemplateIds(trimmed);
                if (descendants is { Count: > 0 })
                {
                    foreach (var descendant in descendants)
                    {
                        templateIds.Add(descendant);
                    }

                    if (itemTemplateCatalog?.IsCategoryNode(trimmed) != true)
                    {
                        templateIds.Add(trimmed);
                    }
                }
                else
                {
                    templateIds.Add(trimmed);
                }
            }
        }
    }

    internal static void AddHideoutTemplateIds(
        IReadOnlyList<HideoutAreaDefinition> definitions,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(result);

        foreach (var area in definitions.Where(static area => string.IsNullOrWhiteSpace(area.ParentAreaId)))
        {
            foreach (var stage in area.Stages.Values)
            {
                foreach (var requirement in stage.Requirements)
                {
                    if (!string.Equals(requirement.Kind, "Item", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var templateId = ProfileValueReader.GetString(requirement.Payload, "templateId")?.Trim();
                    if (!string.IsNullOrWhiteSpace(templateId))
                    {
                        result.Add(templateId);
                    }
                }
            }
        }
    }

    internal static void AddHideoutProductionTemplateIds(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        ISet<string> result)
        => AddHideoutProductionTemplateIds(recipes, result, unlockedRecipeIds: null);

    internal static void AddHideoutProductionTemplateIds(
        IReadOnlyList<HideoutProductionRecipeDefinition> recipes,
        ISet<string> result,
        IReadOnlySet<string>? unlockedRecipeIds)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(result);

        foreach (var recipe in recipes)
        {
            if (recipe.IsLocked && (unlockedRecipeIds is null || !unlockedRecipeIds.Contains(recipe.RecipeId)))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(recipe.EndProductTpl))
            {
                result.Add(recipe.EndProductTpl.Trim());
            }

            foreach (var requirement in recipe.Requirements)
            {
                if (!string.Equals(requirement.Kind, "Item", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(requirement.Kind, "Tool", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var templateId = ProfileValueReader.GetString(requirement.Payload, "templateId")?.Trim();
                if (!string.IsNullOrWhiteSpace(templateId))
                {
                    result.Add(templateId);
                }
            }
        }
    }

    internal static void AddStoryTemplateIds(
        StoryIndexResponseDto? storyIndex,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (storyIndex is null)
        {
            return;
        }

        foreach (var step in storyIndex.Chapters.SelectMany(static chapter => chapter.Steps))
        {
            foreach (var objective in step.Objectives)
            {
                if (objective.RequiredItems is { Count: > 0 })
                {
                    foreach (var requirement in objective.RequiredItems)
                    {
                        AddNormalizedTemplateIds(requirement.TargetItemTpls, result);
                    }
                }
            }
        }

        foreach (var tape in storyIndex.Tapes)
        {
            if (!string.IsNullOrWhiteSpace(tape.TapeId))
            {
                result.Add(tape.TapeId.Trim());
            }
        }

        foreach (var evidence in storyIndex.EvidenceCatalog.MajorItems.Concat(storyIndex.EvidenceCatalog.MinorItems))
        {
            if (!string.IsNullOrWhiteSpace(evidence.ItemTpl))
            {
                result.Add(evidence.ItemTpl.Trim());
            }
        }

        foreach (var reward in storyIndex.Endings.SelectMany(static ending => ending.Rewards))
        {
            if (!string.IsNullOrWhiteSpace(reward.SourceItemTpl))
            {
                result.Add(reward.SourceItemTpl.Trim());
            }
        }
    }

    private StaticTemplateCacheEntry GetOrBuildStaticTemplates(
        TaskTreeIndexResponseDto tree,
        IReadOnlyList<HideoutAreaDefinition> hideoutAreas,
        string hideoutCatalogVersion,
        IReadOnlyList<HideoutProductionRecipeDefinition> productionRecipes,
        string productionCatalogVersion,
        IReadOnlySet<string>? keyTemplateIds,
        string keyCatalogVersion,
        StoryIndexResponseDto? storyIndex = null)
    {
        var storyVersion = storyIndex?.StoryIndexVersion ?? string.Empty;
        var key = (tree.IndexVersion, hideoutCatalogVersion, productionCatalogVersion, keyCatalogVersion, storyVersion,
            _traderAssortOffers?.StockRevision, _mapExfilCatalog?.CacheEpoch, _itemTemplateCatalog is not null);
        lock (StaticTemplateCacheGate)
        {
            var cachedIdx = s_staticTemplateCache.FindIndex(entry => entry.Key == key && ReferenceEquals(entry.Tree, tree));
            if (cachedIdx >= 0)
            {
                var hit = s_staticTemplateCache[cachedIdx];
                if (cachedIdx != s_staticTemplateCache.Count - 1)
                {
                    s_staticTemplateCache.RemoveAt(cachedIdx);
                    s_staticTemplateCache.Add(hit);
                }

                return hit;
            }

            var trackedKeys = CollectTrackedKeyTemplateIds(tree, keyTemplateIds).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
            var combined = new HashSet<string>(ExtractRelevantTemplateIds(tree), StringComparer.OrdinalIgnoreCase);
            foreach (var reward in tree.Traders.SelectMany(static trader => trader.Tasks)
                         .SelectMany(static task => task.Rewards.Concat(task.StartingItems)))
            {
                if (!string.IsNullOrWhiteSpace(reward.SourceItemTpl))
                {
                    combined.Add(reward.SourceItemTpl.Trim());
                }
            }

            AddHideoutTemplateIds(hideoutAreas, combined);
            AddHideoutProductionTemplateIds(productionRecipes, combined);
            AddStoryTemplateIds(storyIndex, combined);
            combined.UnionWith(trackedKeys);
            AddExfilTemplateIds(combined, tree, _mapExfilCatalog);
            if (_traderAssortOffers is not null)
            {
                AddBarterCostTemplateIds(combined, _traderAssortOffers.GetOffersByTemplateIds(combined), _itemTemplateCatalog);
            }

            var cached = new StaticTemplateCacheEntry(
                tree, key, combined.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
                ExtractRequiredCategoryIds(tree).ToFrozenSet(StringComparer.OrdinalIgnoreCase), trackedKeys);
            if (s_staticTemplateCache.Count >= 16)
            {
                s_staticTemplateCache.RemoveAt(0);
            }

            s_staticTemplateCache.Add(cached);
            return cached;
        }
    }

    private static IReadOnlySet<string> CollectTrackedKeyTemplateIds(
        TaskTreeIndexResponseDto tree,
        IReadOnlySet<string>? catalogKeyTemplateIds)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalogKeyTemplateIds is { Count: > 0 })
        {
            AddNormalizedTemplateIds(catalogKeyTemplateIds, result);
        }

        foreach (var task in tree.Traders.SelectMany(static trader => trader.Tasks))
        {
            if (task.RequiredKeys is not { Count: > 0 })
            {
                continue;
            }

            foreach (var req in task.RequiredKeys)
            {
                if (!string.IsNullOrWhiteSpace(req.TemplateId))
                {
                    result.Add(req.TemplateId.Trim());
                }
            }
        }

        return result;
    }

    private static IReadOnlySet<string> ResolveRelevantTemplateIds(
        FrozenSet<string> staticTemplateIds,
        object? pmc,
        JsonUtil? jsonUtil,
        IReadOnlyList<HideoutProductionRecipeDefinition>? productionRecipes = null)
    {
        HashSet<string>? combined = null;
        void AddTemplateId(string templateId)
        {
            if (!staticTemplateIds.Contains(templateId))
            {
                combined ??= new HashSet<string>(staticTemplateIds, StringComparer.OrdinalIgnoreCase);
                combined.Add(templateId);
            }
        }

        ForEachRepeatableTemplateId(
            pmc,
            jsonUtil,
            AddTemplateId);

        if (productionRecipes is { Count: > 0 })
        {
            var unlockedRecipeIds = ExtractUnlockedProductionRecipeIds(pmc);
            if (unlockedRecipeIds.Count > 0)
            {
                foreach (var recipe in productionRecipes)
                {
                    if (!recipe.IsLocked || !unlockedRecipeIds.Contains(recipe.RecipeId))
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(recipe.EndProductTpl))
                    {
                        AddTemplateId(recipe.EndProductTpl.Trim());
                    }

                    foreach (var requirement in recipe.Requirements)
                    {
                        if (!string.Equals(requirement.Kind, "Item", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(requirement.Kind, "Tool", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var templateId = ProfileValueReader.GetString(requirement.Payload, "templateId")?.Trim();
                        if (!string.IsNullOrWhiteSpace(templateId))
                        {
                            AddTemplateId(templateId);
                        }
                    }
                }
            }
        }

        return combined ?? (IReadOnlySet<string>)staticTemplateIds;
    }

    private static IReadOnlySet<string> ExtractUnlockedProductionRecipeIds(object? pmc)
    {
        var unlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unlockedInfo = ProfileValueReader.GetObject(pmc, "UnlockedInfo", "unlockedInfo");
        var recipesObj = ProfileValueReader.GetObject(unlockedInfo, "UnlockedProductionRecipe", "unlockedProductionRecipe");
        if (recipesObj is not IEnumerable recipes)
        {
            return unlocked;
        }

        foreach (var entry in recipes)
        {
            var id = entry?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(id))
            {
                unlocked.Add(id);
            }
        }

        return unlocked;
    }

    private IReadOnlyList<ScavInventoryItemDto> ReadScavItems(string profileId, IReadOnlySet<string> tracked)
    {
        if (_saveServer is null || !MongoId.IsValidMongoId(profileId)
            || !_saveServer.GetProfiles().TryGetValue(new MongoId(profileId), out var profile)
            || profile.CharacterData?.ScavData is not { } scav)
        {
            return [];
        }

        var inventory = PmcProfileReader.ReadInventory(scav);
        var counts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in inventory.Items)
        {
            if (string.IsNullOrWhiteSpace(item.TemplateId) || item.StackCount <= 0
                || item.SlotId is "Pockets" or "Scabbard" or "SecuredContainer"
                || inventory.GetGeneralLocation(item) is InventoryLocation.Excluded or InventoryLocation.SecuredContainer)
            {
                continue;
            }

            counts[item.TemplateId] = Math.Min(int.MaxValue,
                counts.GetValueOrDefault(item.TemplateId) + Math.Min(int.MaxValue, item.StackCount));
        }

        return counts.OrderByDescending(pair => tracked.Contains(pair.Key))
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .Select(pair => new ScavInventoryItemDto(pair.Key, (int)pair.Value,
                _displayNameResolver?.ItemNameOrTpl(pair.Key)))
            .ToArray();
    }

    private IReadOnlyList<StashWeaponDurabilityDto> ReadWeaponDurabilities(
        ParsedPmcInventory inventory, IReadOnlySet<string> tracked)
    {
        const string weaponCategory = "5422acb9af1c889c16000029";
        var weapons = new List<StashWeaponDurabilityDto>();
        foreach (var item in inventory.Items)
        {
            if (item.Upd is null || !tracked.Contains(item.TemplateId)
                || _itemTemplateCatalog?.IsInCategory(item.TemplateId, weaponCategory) != true
                || inventory.GetGeneralLocation(item) != InventoryLocation.Stash)
            {
                continue;
            }

            var repair = ProfileValueReader.GetObject(item.Upd, "Repairable");
            if (ProfileValueReader.TryGetDouble(repair, "Durability") is double current && double.IsFinite(current)
                && ProfileValueReader.TryGetDouble(repair, "MaxDurability") is double max && double.IsFinite(max))
            {
                weapons.Add(new StashWeaponDurabilityDto(item.TemplateId, current, max));
            }
        }

        return weapons.OrderBy(w => w.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(w => w.Durability).ThenByDescending(w => w.MaxDurability).ToArray();
    }

    private static CashBalancesDto ExtractCashBalances(ParsedPmcInventory inventory)
    {
        long rub = 0;
        long usd = 0;
        long eur = 0;
        foreach (var item in inventory.Items)
        {
            var isRub = string.Equals(item.TemplateId, RubTemplateId, StringComparison.OrdinalIgnoreCase);
            var isUsd = string.Equals(item.TemplateId, UsdTemplateId, StringComparison.OrdinalIgnoreCase);
            var isEur = string.Equals(item.TemplateId, EurTemplateId, StringComparison.OrdinalIgnoreCase);
            if ((!isRub && !isUsd && !isEur) || inventory.GetGeneralLocation(item) == InventoryLocation.Excluded)
            {
                continue;
            }

            if (isRub) rub += item.StackCount;
            else if (isUsd) usd += item.StackCount;
            else eur += item.StackCount;
        }

        return new CashBalancesDto(rub, usd, eur);
    }

    internal static string ComputeItemsVersion(
        TaskStatusProfileDto profile,
        string indexVersion,
        IEnumerable<string> relevantTemplateIds,
        IReadOnlyList<RequiredItemInventoryStackDto> stacks,
        IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? categoryCounts = null,
        PmcLoadoutSnapshotDto? loadout = null,
        IReadOnlyList<OwnedKeyStatusDto>? ownedKeys = null,
        CashBalancesDto? cashBalances = null,
        InventoryDetails? details = null,
        string? localeCode = null)
    {
        var hashInput = new StringBuilder(8 * 1024);
        hashInput.Append(ApiVersion).Append('|')
            .Append(localeCode).Append('|')
            .Append(indexVersion).Append('|')
            .Append(profile.ProfileId).Append('|')
            .Append(profile.Nickname).Append('|')
            .Append(profile.Side).Append('|')
            .Append(profile.Level).Append('\n');

        foreach (var templateId in relevantTemplateIds
                     .Where(static id => !string.IsNullOrWhiteSpace(id))
                     .Select(static id => id.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(static id => id, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("tracked|").Append(templateId).Append('\n');
        }

        foreach (var stack in stacks
                     .OrderBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenByDescending(static item => item.FoundInRaid)
                     .ThenBy(static item => item.DogtagLevel)
                     .ThenBy(static item => item.DogtagSide, StringComparer.Ordinal)
                     .ThenBy(static item => item.DurabilityPercent)
                     .ThenBy(static item => item.IsEncoded)
                     .ThenBy(static item => item.Count)
                     .ThenBy(static item => item.EquippedCount)
                     .ThenBy(static item => item.CarriedCount))
        {
            hashInput.Append("stack|").Append(stack.TemplateId).Append('|')
                .Append(stack.Count).Append('|')
                .Append(stack.FoundInRaid ? '1' : '0').Append('|')
                .Append(stack.DogtagLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.DurabilityPercent?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.IsEncoded?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.EquippedCount).Append('|')
                .Append(stack.CarriedCount).Append('|')
                .Append(stack.DogtagSide).Append('\n');
        }

        if (categoryCounts is { Count: > 0 })
        {
            foreach (var entry in categoryCounts.OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
            {
                hashInput.Append("cat|").Append(entry.Key).Append('|')
                    .Append(entry.Value.Total).Append('|')
                    .Append(entry.Value.Fir).Append('\n');
            }
        }

        AppendLoadoutVersionFields(hashInput, loadout);

        if (ownedKeys is { Count: > 0 })
        {
            foreach (var key in ownedKeys.OrderBy(static k => k.TemplateId, StringComparer.OrdinalIgnoreCase))
            {
                hashInput.Append("key|").Append(key.TemplateId).Append('|')
                    .Append(key.InPouchCount).Append('|')
                    .Append(key.InStashCount).Append('|')
                    .Append(key.CarriedCount).Append('|')
                    .Append(key.RemainingUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.MaxUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.PouchRemainingUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.CarriedRemainingUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.StashRemainingUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.ExhaustedCount).Append('\n');
            }
        }

        if (cashBalances is not null)
        {
            hashInput.Append("cash|")
                .Append(cashBalances.Rub).Append('|')
                .Append(cashBalances.Usd).Append('|')
                .Append(cashBalances.Eur).Append('\n');
        }

        if (details is not null)
        {
            hashInput.Append("details|").Append(System.Text.Json.JsonSerializer.Serialize(details));
        }

        return Sha256Hex.Compute(hashInput.ToString());
    }

    private static void AppendLoadoutVersionFields(StringBuilder hashInput, PmcLoadoutSnapshotDto? loadout)
    {
        if (loadout is null)
        {
            return;
        }

        foreach (var weapon in loadout.EquippedWeapons
                     .OrderBy(static w => w.SlotId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static w => w.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static w => w.Label, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("weapon|").Append(weapon.SlotId).Append('|')
                .Append(weapon.TemplateId).Append('|')
                .Append(weapon.Label).Append('\n');
            foreach (var mod in weapon.AttachedMods
                         .OrderBy(static m => m.TemplateId, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static m => m.Label, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static m => m.SlotId ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                hashInput.Append("wmod|").Append(weapon.SlotId).Append('|')
                    .Append(mod.TemplateId).Append('|')
                    .Append(mod.Label).Append('|')
                    .Append(mod.SlotId ?? string.Empty).Append('\n');
            }
        }

        foreach (var gear in loadout.EquippedGear
                     .OrderBy(static g => g.SlotId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static g => g.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static g => g.Label, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("gear|").Append(gear.SlotId ?? string.Empty).Append('|')
                .Append(gear.TemplateId).Append('|')
                .Append(gear.Label).Append('\n');
        }

        foreach (var carried in loadout.CarriedItems
                     .OrderBy(static c => c.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static c => c.Label, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("carried|").Append(carried.TemplateId).Append('|')
                .Append(carried.Label).Append('|')
                .Append(carried.Count).Append('|')
                .Append(carried.FirCount).Append('|')
                .Append(carried.InSecuredContainerCount).Append('|')
                .Append(carried.InSpecialSlotCount).Append('\n');
        }

        foreach (var item in loadout.TaskRaidItems
                     .OrderBy(static q => q.ItemId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.Label, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("qraid|").Append(item.ItemId).Append('|')
                .Append(item.TemplateId).Append('|')
                .Append(item.Label).Append('\n');
        }

        foreach (var item in loadout.TaskStashItems
                     .OrderBy(static q => q.ItemId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.Label, StringComparer.OrdinalIgnoreCase))
        {
            hashInput.Append("qstash|").Append(item.ItemId).Append('|')
                .Append(item.TemplateId).Append('|')
                .Append(item.Label).Append('\n');
        }
    }

    internal static void AddRepeatableTemplateIds(
        object? pmc,
        ISet<string> result,
        JsonUtil? jsonUtil = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ForEachRepeatableTemplateId(pmc, jsonUtil, templateId => result.Add(templateId));
    }

    private static void ForEachRepeatableTemplateId(
        object? pmc,
        JsonUtil? jsonUtil,
        Action<string> onTemplateId)
    {
        JsonUtil? effectiveJsonUtil = null;
        foreach (var (_, _, rq) in RepeatableTaskConditionReader.EnumerateActiveTasks(pmc))
        {
            try
            {
                effectiveJsonUtil ??= jsonUtil ?? s_fallbackJsonUtil.Value;
                var (_, objectives) = RepeatableTaskConditionReader.FlattenAvailableForFinish(rq, effectiveJsonUtil);
                foreach (var obj in objectives)
                {
                    foreach (var leaf in obj.Leaves)
                    {
                        if (leaf.RequiredItems is { Count: > 0 })
                        {
                            foreach (var req in leaf.RequiredItems)
                            {
                                if (req.IsTaskItem != true)
                                {
                                    VisitNormalizedTemplateIds(req.TargetItemTpls, onTemplateId);
                                }
                            }
                        }

                        foreach (var tpl in EnumerateRaidConstraintTemplateIds(leaf.RaidConstraints))
                        {
                            onTemplateId(tpl);
                        }

                        if (leaf.WeaponAssembly is { } weapon)
                        {
                            VisitNormalizedTemplateIds(weapon.TargetItemTpls, onTemplateId);
                            VisitNormalizedTemplateIds(weapon.ContainsItemTpls, onTemplateId);
                        }
                    }
                }

                if (rq.Rewards is { Count: > 0 })
                {
                    foreach (var rewardList in rq.Rewards.Values)
                    {
                        if (rewardList is null)
                        {
                            continue;
                        }

                        foreach (var reward in rewardList)
                        {
                            if (reward?.Items is not { Count: > 0 })
                            {
                                continue;
                            }

                            HashSet<string>? itemIds = null;
                            foreach (var item in reward.Items)
                            {
                                if (item is not null && !item.Id.IsEmpty)
                                {
                                    itemIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                    itemIds.Add(item.Id.ToString());
                                }
                            }

                            foreach (var item in reward.Items)
                            {
                                if (item is null || item.Template.IsEmpty)
                                {
                                    continue;
                                }

                                var parentId = item.ParentId?.Trim();
                                var isRootItem = string.IsNullOrEmpty(parentId)
                                    || string.Equals(parentId, "hideout", StringComparison.OrdinalIgnoreCase)
                                    || itemIds?.Contains(parentId) != true;
                                if (!isRootItem)
                                {
                                    continue;
                                }

                                var tpl = item.Template.ToString().Trim();
                                if (tpl.Length > 0)
                                {
                                    onTemplateId(tpl);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed repeatable task payloads during inventory tracking.
            }
        }
    }

    internal static IReadOnlySet<string> ExtractRequiredCategoryIds(TaskTreeIndexResponseDto tree)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var task in tree.Traders.SelectMany(static trader => trader.Tasks))
        {
            if (task.Objectives is not { Count: > 0 })
            {
                continue;
            }

            var stack = new Stack<TaskConditionNodeDto>(task.Objectives);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node.WeaponAssembly?.RequiredCategoryIds is { Count: > 0 } categories)
                {
                    AddNormalizedTemplateIds(categories, result);
                }

                if (node.Children is { Count: > 0 })
                {
                    foreach (var child in node.Children)
                    {
                        stack.Push(child);
                    }
                }
            }
        }

        return result;
    }

    internal static IReadOnlyDictionary<string, RequiredItemCategoryCountDto> CountRequiredCategories(
        IEnumerable<object?> inventoryItems,
        IReadOnlySet<string> requiredCategoryIds,
        SptItemTemplateCatalog itemTemplateCatalog)
        => CountRequiredCategories(PmcProfileReader.MaterializeInventoryItems(inventoryItems), requiredCategoryIds, itemTemplateCatalog);

    private static IReadOnlyDictionary<string, RequiredItemCategoryCountDto> CountRequiredCategories(
        ParsedPmcInventory inventory,
        IReadOnlySet<string> requiredCategoryIds,
        SptItemTemplateCatalog itemTemplateCatalog,
        SortedDictionary<string, IReadOnlyList<string>>? names = null,
        SptDisplayNameResolver? display = null)
    {
        var totals = new Dictionary<string, (long Total, long Fir)>(StringComparer.OrdinalIgnoreCase);
        foreach (var catId in requiredCategoryIds)
        {
            totals[catId] = (0, 0);
        }

        foreach (var item in inventory.Items)
        {
            var templateId = item.TemplateId;
            var location = inventory.GetGeneralLocation(item);
            if (string.IsNullOrWhiteSpace(templateId) || location == InventoryLocation.Excluded)
            {
                continue;
            }

            var ancestors = itemTemplateCatalog.GetAncestorChain(templateId);
            if (ancestors.Count == 0)
            {
                continue;
            }

            List<string>? matchedCategories = null;
            for (var i = 0; i < ancestors.Count; i++)
            {
                var ancestor = ancestors[i];
                if (requiredCategoryIds.Contains(ancestor))
                {
                    matchedCategories ??= new List<string>(2);
                    if (!matchedCategories.Contains(ancestor, StringComparer.OrdinalIgnoreCase))
                    {
                        matchedCategories.Add(ancestor);
                    }
                }
            }

            if (matchedCategories is null)
            {
                continue;
            }

            var stack = item.StackCount;
            var foundInRaid = item.FoundInRaid;

            for (var i = 0; i < matchedCategories.Count; i++)
            {
                var catId = matchedCategories[i];
                if (names is not null && display is not null && location == InventoryLocation.Stash)
                {
                    var matches = names.GetValueOrDefault(catId) ?? [];
                    if (matches.Count < 5)
                    {
                        var name = display.ItemNameOrTpl(templateId);
                        if (!matches.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            names[catId] = [.. matches, name];
                        }
                    }
                }

                var (prevTotal, prevFir) = totals[catId];
                totals[catId] = (prevTotal + stack, prevFir + (foundInRaid ? stack : 0L));
            }
        }

        var result = new Dictionary<string, RequiredItemCategoryCountDto>(totals.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (catId, counts) in totals)
        {
            result[catId] = new RequiredItemCategoryCountDto(
                Total: (int)Math.Clamp(counts.Total, 0L, int.MaxValue),
                Fir: (int)Math.Clamp(counts.Fir, 0L, int.MaxValue));
        }

        return result;
    }

    private static void AddNormalizedTemplateIds(IEnumerable<string>? templateIds, ISet<string> result)
    {
        if (templateIds is null)
        {
            return;
        }

        foreach (var templateId in templateIds)
        {
            if (!string.IsNullOrWhiteSpace(templateId))
            {
                result.Add(templateId.Trim());
            }
        }
    }

    private static void VisitNormalizedTemplateIds(IEnumerable<string>? templateIds, Action<string> onTemplateId)
    {
        if (templateIds is null)
        {
            return;
        }

        foreach (var templateId in templateIds)
        {
            if (!string.IsNullOrWhiteSpace(templateId))
            {
                onTemplateId(templateId.Trim());
            }
        }
    }

    internal sealed record InventoryDetails(
        IReadOnlyList<ScavInventoryItemDto> ScavItems,
        IReadOnlyDictionary<string, IReadOnlyList<string>> CategoryMatchedItemNames,
        IReadOnlyList<StashWeaponDurabilityDto> StashWeaponDurabilities);

    internal sealed class PreparedRequiredItemInventorySnapshot
    {
        internal PreparedRequiredItemInventorySnapshot(
            RequiredItemInventoryVersionResponseDto version,
            IReadOnlyList<RequiredItemInventoryStackDto> stacks,
            IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? categoryCounts = null,
            PmcLoadoutSnapshotDto? loadout = null,
            IReadOnlyList<OwnedKeyStatusDto>? ownedKeys = null,
            CashBalancesDto? cashBalances = null,
            InventoryDetails? details = null,
            string? productionCatalogVersion = null,
            long? traderStockRevision = null)
        {
            Version = version;
            Stacks = stacks;
            CategoryCounts = categoryCounts;
            Loadout = loadout;
            OwnedKeys = ownedKeys;
            CashBalances = cashBalances;
            Details = details;
            ProductionCatalogVersion = productionCatalogVersion ?? string.Empty;
            TraderStockRevision = traderStockRevision;
        }

        internal RequiredItemInventoryVersionResponseDto Version { get; }

        internal IReadOnlyList<RequiredItemInventoryStackDto> Stacks { get; }

        internal IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? CategoryCounts { get; }

        internal PmcLoadoutSnapshotDto? Loadout { get; }

        internal IReadOnlyList<OwnedKeyStatusDto>? OwnedKeys { get; }

        internal InventoryDetails? Details { get; }

        internal CashBalancesDto? CashBalances { get; }

        internal string ProductionCatalogVersion { get; }

        internal long? TraderStockRevision { get; }
    }

    private sealed record StaticTemplateCacheEntry(
        TaskTreeIndexResponseDto Tree,
        (string Index, string Hideout, string Production, string Keys, string Story, long? Stock, long? Exfil, bool HasTemplates) Key,
        FrozenSet<string> TemplateIds,
        FrozenSet<string> RequiredCategoryIds,
        FrozenSet<string> TrackedKeyTemplateIds);
}
