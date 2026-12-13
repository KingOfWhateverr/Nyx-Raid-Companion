using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Items;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileRequiredItemInventorySnapshotProvider
{
    private const string ApiVersion = RaidBoardVersions.ApiVersion;
    private static readonly TimeSpan SnapshotCacheLifetime = TimeSpan.FromSeconds(2);
    private static readonly object StaticTemplateCacheGate = new();
    private static StaticTemplateCacheEntry? s_staticTemplateCache;

    private readonly SelectedPmcProfileResolver _profileResolver;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly ProfileInventoryCounter _inventoryCounter;
    private readonly HideoutCatalogFileService _hideoutCatalog;
    private readonly RaidBoardSnapshotCache _snapshotCache;
    private readonly SptItemTemplateCatalog? _itemTemplateCatalog;
    private readonly JsonUtil? _jsonUtil;
    private readonly SptDisplayNameResolver? _displayNameResolver;
    private readonly PmcLoadoutSnapshotExtractor _loadoutExtractor;
    private readonly HideoutProductionCatalogFileService? _productionCatalog;
    private readonly QuestKeyCatalog? _questKeyCatalog;

    public ProfileRequiredItemInventorySnapshotProvider(
        SelectedPmcProfileResolver profileResolver,
        QuestIndexProvider questIndexProvider,
        ProfileInventoryCounter inventoryCounter,
        HideoutCatalogFileService hideoutCatalog,
        RaidBoardSnapshotCache snapshotCache,
        SptItemTemplateCatalog? itemTemplateCatalog = null,
        JsonUtil? jsonUtil = null,
        SptDisplayNameResolver? displayNameResolver = null,
        PmcLoadoutSnapshotExtractor? loadoutExtractor = null,
        HideoutProductionCatalogFileService? productionCatalog = null,
        QuestKeyCatalog? questKeyCatalog = null)
    {
        _profileResolver = profileResolver;
        _questIndexProvider = questIndexProvider;
        _inventoryCounter = inventoryCounter;
        _hideoutCatalog = hideoutCatalog;
        _snapshotCache = snapshotCache;
        _itemTemplateCatalog = itemTemplateCatalog;
        _jsonUtil = jsonUtil;
        _displayNameResolver = displayNameResolver;
        _loadoutExtractor = loadoutExtractor ?? new PmcLoadoutSnapshotExtractor();
        _productionCatalog = productionCatalog;
        _questKeyCatalog = questKeyCatalog;
    }

    public RequiredItemInventoryVersionResponseDto BuildVersion(string? requestedProfileId = null)
        => BuildVersion(PrepareSnapshot(requestedProfileId));

    public RequiredItemInventoryResponseDto Build(string? requestedProfileId = null)
        => Build(PrepareSnapshot(requestedProfileId));

    internal RequiredItemInventoryVersionResponseDto BuildVersion(
        SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto tree)
        => BuildVersion(PrepareSnapshot(resolved, tree));

    internal PreparedRequiredItemInventorySnapshot PrepareSnapshot(string? requestedProfileId = null)
        => PrepareSnapshot(new SelectedPmcProfileResult(_profileResolver.Resolve(requestedProfileId)), tree: null);

    private PreparedRequiredItemInventorySnapshot PrepareSnapshot(SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto? tree)
    {
        return _snapshotCache.GetOrCreate(
            "required-items",
            resolved.ProfileId,
            SnapshotCacheLifetime,
            () => PrepareSnapshotCore(resolved, tree ?? _questIndexProvider.GetOrBuildTree()),
            cached => tree is null || cached.Version.IndexVersion == tree.IndexVersion);
    }

    private PreparedRequiredItemInventorySnapshot PrepareSnapshotCore(SelectedPmcProfileResult resolved, QuestTreeIndexResponseDto tree)
    {
        var pmc = resolved.PmcData;
        var hideoutAreas = _hideoutCatalog.LoadAreas(out var hideoutCatalogVersion);
        var productionCatalogVersion = string.Empty;
        var productionRecipes = _productionCatalog is not null
            ? _productionCatalog.LoadRecipes(out productionCatalogVersion)
            : Array.Empty<HideoutProductionRecipeDefinition>();

        var keyTemplateIds = _questKeyCatalog?.GetAllKeyTemplateIds();
        var templates = GetOrBuildStaticTemplates(
            tree,
            hideoutAreas,
            hideoutCatalogVersion,
            productionRecipes,
            productionCatalogVersion,
            keyTemplateIds,
            _questKeyCatalog?.Version ?? string.Empty);
        var relevantTemplateIds = ResolveRelevantTemplateIds(templates.TemplateIds, pmc, _jsonUtil);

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
        var categoryCounts = requiredCategoryIds.Count > 0 && _itemTemplateCatalog is not null
            ? CountRequiredCategories(inventory, requiredCategoryIds, _itemTemplateCatalog)
            : null;

        var profile = resolved.Profile;
        var version = new RequiredItemInventoryVersionResponseDto(
            ApiVersion,
            tree.IndexVersion,
            ComputeItemsVersion(profile, tree.IndexVersion, relevantTemplateIds, stacks, categoryCounts, loadout, ownedKeys),
            DateTimeOffset.UtcNow.UtcDateTime.ToString("O"),
            profile,
            relevantTemplateIds.Count);

        return new PreparedRequiredItemInventorySnapshot(version, stacks, categoryCounts, loadout, ownedKeys);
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
            prepared.OwnedKeys);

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

    internal static IReadOnlySet<string> ExtractRelevantTemplateIds(QuestTreeIndexResponseDto tree)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in tree.Traders.SelectMany(static trader => trader.Quests))
        {
            AddRelevantTemplateIds(quest.Objectives, result);
        }

        return result;
    }

    internal static void AddRelevantTemplateIds(
        IReadOnlyList<QuestConditionNodeDto>? objectives,
        ISet<string> result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (objectives is null || objectives.Count == 0)
        {
            return;
        }

        var stack = new Stack<QuestConditionNodeDto>(objectives);
        while (stack.Count > 0)
        {
            var objective = stack.Pop();
            if (objective.RequiredItems is { Count: > 0 })
            {
                foreach (var requirement in objective.RequiredItems)
                {
                    if (requirement.IsQuestItem == true)
                    {
                        continue;
                    }

                    AddNormalizedTemplateIds(requirement.TargetItemTpls, result);
                }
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
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(result);

        foreach (var recipe in recipes)
        {
            if (recipe.IsLocked)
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

    private static StaticTemplateCacheEntry GetOrBuildStaticTemplates(
        QuestTreeIndexResponseDto tree,
        IReadOnlyList<HideoutAreaDefinition> hideoutAreas,
        string hideoutCatalogVersion,
        IReadOnlyList<HideoutProductionRecipeDefinition> productionRecipes,
        string productionCatalogVersion,
        IReadOnlySet<string>? keyTemplateIds,
        string keyCatalogVersion)
    {
        var key = (tree.IndexVersion, hideoutCatalogVersion, productionCatalogVersion, keyCatalogVersion);
        var cached = Volatile.Read(ref s_staticTemplateCache);
        if (cached is not null && cached.Key == key && ReferenceEquals(cached.Tree, tree))
        {
            return cached;
        }

        lock (StaticTemplateCacheGate)
        {
            cached = s_staticTemplateCache;
            if (cached is not null && cached.Key == key && ReferenceEquals(cached.Tree, tree))
            {
                return cached;
            }

            var trackedKeys = CollectTrackedKeyTemplateIds(tree, keyTemplateIds).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
            var combined = new HashSet<string>(ExtractRelevantTemplateIds(tree), StringComparer.OrdinalIgnoreCase);
            AddHideoutTemplateIds(hideoutAreas, combined);
            AddHideoutProductionTemplateIds(productionRecipes, combined);
            combined.UnionWith(trackedKeys);

            cached = new StaticTemplateCacheEntry(
                tree, key, combined.ToFrozenSet(StringComparer.OrdinalIgnoreCase),
                ExtractRequiredCategoryIds(tree).ToFrozenSet(StringComparer.OrdinalIgnoreCase), trackedKeys);
            Volatile.Write(ref s_staticTemplateCache, cached);
            return cached;
        }
    }

    private static IReadOnlySet<string> CollectTrackedKeyTemplateIds(
        QuestTreeIndexResponseDto tree,
        IReadOnlySet<string>? catalogKeyTemplateIds)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalogKeyTemplateIds is { Count: > 0 })
        {
            AddNormalizedTemplateIds(catalogKeyTemplateIds, result);
        }

        foreach (var quest in tree.Traders.SelectMany(static trader => trader.Quests))
        {
            if (quest.RequiredKeys is not { Count: > 0 })
            {
                continue;
            }

            foreach (var req in quest.RequiredKeys)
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
        JsonUtil? jsonUtil)
    {
        HashSet<string>? combined = null;
        ForEachRepeatableTemplateId(
            pmc,
            jsonUtil,
            templateId =>
            {
                if (!staticTemplateIds.Contains(templateId))
                {
                    combined ??= new HashSet<string>(staticTemplateIds, StringComparer.OrdinalIgnoreCase);
                    combined.Add(templateId);
                }
            });

        return combined ?? (IReadOnlySet<string>)staticTemplateIds;
    }

    internal static string ComputeItemsVersion(
        QuestStatusProfileDto profile,
        string indexVersion,
        IEnumerable<string> relevantTemplateIds,
        IReadOnlyList<RequiredItemInventoryStackDto> stacks,
        IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? categoryCounts = null,
        PmcLoadoutSnapshotDto? loadout = null,
        IReadOnlyList<OwnedKeyStatusDto>? ownedKeys = null)
    {
        var canonical = new StringBuilder(8 * 1024);
        canonical.Append(ApiVersion).Append('|')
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
            canonical.Append("tracked|").Append(templateId).Append('\n');
        }

        foreach (var stack in stacks
                     .OrderBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenByDescending(static item => item.FoundInRaid)
                     .ThenBy(static item => item.DogtagLevel)
                     .ThenBy(static item => item.DurabilityPercent)
                     .ThenBy(static item => item.IsEncoded)
                     .ThenBy(static item => item.Count)
                     .ThenBy(static item => item.EquippedCount))
        {
            canonical.Append("stack|").Append(stack.TemplateId).Append('|')
                .Append(stack.Count).Append('|')
                .Append(stack.FoundInRaid ? '1' : '0').Append('|')
                .Append(stack.DogtagLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.DurabilityPercent?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.IsEncoded?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                .Append(stack.EquippedCount).Append('\n');
        }

        if (categoryCounts is { Count: > 0 })
        {
            foreach (var entry in categoryCounts.OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
            {
                canonical.Append("cat|").Append(entry.Key).Append('|')
                    .Append(entry.Value.Total).Append('|')
                    .Append(entry.Value.Fir).Append('\n');
            }
        }

        AppendLoadoutToCanonicalVersion(canonical, loadout);

        if (ownedKeys is { Count: > 0 })
        {
            foreach (var key in ownedKeys.OrderBy(static k => k.TemplateId, StringComparer.OrdinalIgnoreCase))
            {
                canonical.Append("key|").Append(key.TemplateId).Append('|')
                    .Append(key.InPouchCount).Append('|')
                    .Append(key.InStashCount).Append('|')
                    .Append(key.CarriedCount).Append('|')
                    .Append(key.RemainingUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
                    .Append(key.MaxUses?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('\n');
            }
        }

        return Sha256Hex.Compute(canonical.ToString());
    }

    private static void AppendLoadoutToCanonicalVersion(StringBuilder canonical, PmcLoadoutSnapshotDto? loadout)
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
            canonical.Append("weapon|").Append(weapon.SlotId).Append('|')
                .Append(weapon.TemplateId).Append('|')
                .Append(weapon.Label).Append('\n');
            foreach (var mod in weapon.AttachedMods
                         .OrderBy(static m => m.TemplateId, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static m => m.Label, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(static m => m.SlotId ?? string.Empty, StringComparer.OrdinalIgnoreCase))
            {
                canonical.Append("wmod|").Append(weapon.SlotId).Append('|')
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
            canonical.Append("gear|").Append(gear.SlotId ?? string.Empty).Append('|')
                .Append(gear.TemplateId).Append('|')
                .Append(gear.Label).Append('\n');
        }

        foreach (var carried in loadout.CarriedItems
                     .OrderBy(static c => c.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static c => c.Label, StringComparer.OrdinalIgnoreCase))
        {
            canonical.Append("carried|").Append(carried.TemplateId).Append('|')
                .Append(carried.Label).Append('|')
                .Append(carried.Count).Append('|')
                .Append(carried.FirCount).Append('|')
                .Append(carried.InSecuredContainerCount).Append('\n');
        }

        foreach (var item in loadout.QuestRaidItems
                     .OrderBy(static q => q.ItemId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.Label, StringComparer.OrdinalIgnoreCase))
        {
            canonical.Append("qraid|").Append(item.ItemId).Append('|')
                .Append(item.TemplateId).Append('|')
                .Append(item.Label).Append('\n');
        }

        foreach (var item in loadout.QuestStashItems
                     .OrderBy(static q => q.ItemId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.TemplateId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static q => q.Label, StringComparer.OrdinalIgnoreCase))
        {
            canonical.Append("qstash|").Append(item.ItemId).Append('|')
                .Append(item.TemplateId).Append('|')
                .Append(item.Label).Append('\n');
        }
    }

    internal static void AddRepeatableTemplateIds(
        object? pmc,
        ISet<string> result,
        JsonUtil? jsonUtil)
    {
        ArgumentNullException.ThrowIfNull(result);
        ForEachRepeatableTemplateId(pmc, jsonUtil, templateId => result.Add(templateId));
    }

    private static void ForEachRepeatableTemplateId(
        object? pmc,
        JsonUtil? jsonUtil,
        Action<string> onTemplateId)
    {
        foreach (var (_, _, rq) in RepeatableQuestConditionReader.EnumerateActiveQuests(pmc))
        {
            try
            {
                var (_, objectives) = RepeatableQuestConditionReader.FlattenAvailableForFinish(rq, jsonUtil);
                foreach (var obj in objectives)
                {
                    foreach (var leaf in obj.Leaves)
                    {
                        if (leaf.RequiredItems is { Count: > 0 })
                        {
                            foreach (var req in leaf.RequiredItems)
                            {
                                if (req.IsQuestItem != true)
                                {
                                    VisitNormalizedTemplateIds(req.TargetItemTpls, onTemplateId);
                                }
                            }
                        }

                        if (leaf.WeaponAssembly is { } weapon)
                        {
                            VisitNormalizedTemplateIds(weapon.TargetItemTpls, onTemplateId);
                            VisitNormalizedTemplateIds(weapon.ContainsItemTpls, onTemplateId);
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed repeatable quest payloads during inventory tracking.
            }
        }
    }

    internal static IReadOnlySet<string> ExtractRequiredCategoryIds(QuestTreeIndexResponseDto tree)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in tree.Traders.SelectMany(static trader => trader.Quests))
        {
            if (quest.Objectives is not { Count: > 0 })
            {
                continue;
            }

            var stack = new Stack<QuestConditionNodeDto>(quest.Objectives);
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
        SptItemTemplateCatalog itemTemplateCatalog)
    {
        var totals = new Dictionary<string, (long Total, long Fir)>(StringComparer.OrdinalIgnoreCase);
        foreach (var catId in requiredCategoryIds)
        {
            totals[catId] = (0, 0);
        }

        foreach (var item in inventory.Items)
        {
            var templateId = item.TemplateId;
            if (string.IsNullOrWhiteSpace(templateId))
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

    internal sealed class PreparedRequiredItemInventorySnapshot
    {
        internal PreparedRequiredItemInventorySnapshot(
            RequiredItemInventoryVersionResponseDto version,
            IReadOnlyList<RequiredItemInventoryStackDto> stacks,
            IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? categoryCounts = null,
            PmcLoadoutSnapshotDto? loadout = null,
            IReadOnlyList<OwnedKeyStatusDto>? ownedKeys = null)
        {
            Version = version;
            Stacks = stacks;
            CategoryCounts = categoryCounts;
            Loadout = loadout;
            OwnedKeys = ownedKeys;
        }

        internal RequiredItemInventoryVersionResponseDto Version { get; }

        internal IReadOnlyList<RequiredItemInventoryStackDto> Stacks { get; }

        internal IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? CategoryCounts { get; }

        internal PmcLoadoutSnapshotDto? Loadout { get; }

        internal IReadOnlyList<OwnedKeyStatusDto>? OwnedKeys { get; }
    }

    private sealed record StaticTemplateCacheEntry(
        QuestTreeIndexResponseDto Tree,
        (string Index, string Hideout, string Production, string Keys) Key,
        FrozenSet<string> TemplateIds,
        FrozenSet<string> RequiredCategoryIds,
        FrozenSet<string> TrackedKeyTemplateIds);
}
