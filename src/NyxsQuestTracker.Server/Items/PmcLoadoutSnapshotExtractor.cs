using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class PmcLoadoutSnapshotExtractor
{
    private const int MaxTraversalDepth = 32;

    private static readonly PmcLoadoutSnapshotDto EmptySnapshot = new([], [], [], [], []);
    private static readonly IReadOnlySet<string> EmptyEquippedItemIds =
        Array.Empty<string>().ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] WeaponSlotOrder =
    [
        "FirstPrimaryWeapon",
        "SecondPrimaryWeapon",
        "Holster",
        "Scabbard",
    ];

    private static readonly string[] GearSlotOrder =
    [
        "Headwear",
        "FaceCover",
        "Earpiece",
        "Eyewear",
        "ArmBand",
        "ArmorVest",
        "TacticalVest",
        "Backpack",
    ];

    private static readonly Dictionary<string, int> WeaponSlotRanks = BuildSlotRanks(WeaponSlotOrder);
    private static readonly Dictionary<string, int> GearSlotRanks = BuildSlotRanks(GearSlotOrder);

    private static readonly HashSet<string> AccessoryParentGearSlots = new(StringComparer.OrdinalIgnoreCase)
    {
        "Headwear",
        "FaceCover",
        "Eyewear",
    };

    private static readonly HashSet<string> ArmorInsertExactSlotIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "Collar",
        "Groin",
        "Groin_back",
        "Shoulder_l",
        "Shoulder_r",
        "Helmet_top",
        "Helmet_back",
        "Helmet_ears",
        "helmet_eyes",
        "helmet_jaw",
    };

    public PmcLoadoutSnapshotDto Extract(
        object? pmc,
        IEnumerable<object?>? inventoryItems = null,
        SptDisplayNameResolver? displayNameResolver = null)
        => ExtractCore(pmc, inventoryItems, displayNameResolver, collectEquippedIds: false).Snapshot;

    public (PmcLoadoutSnapshotDto Snapshot, IReadOnlySet<string> EquippedItemIds) ExtractWithEquippedIds(
        object? pmc,
        IEnumerable<object?>? inventoryItems = null,
        SptDisplayNameResolver? displayNameResolver = null)
    {
        var (snapshot, equippedItemIds) = ExtractCore(pmc, inventoryItems, displayNameResolver, collectEquippedIds: true);
        return (snapshot, equippedItemIds ?? EmptyEquippedItemIds);
    }

    private static (PmcLoadoutSnapshotDto Snapshot, HashSet<string>? EquippedItemIds) ExtractCore(
        object? pmc,
        IEnumerable<object?>? inventoryItems,
        SptDisplayNameResolver? displayNameResolver,
        bool collectEquippedIds)
    {
        var inventory = ProfileValueReader.GetObject(pmc, "Inventory", "inventory");
        if (inventory is null)
        {
            return (EmptySnapshot, null);
        }

        var equipmentRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "Equipment", "equipment"));
        var questRaidRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestRaidItems", "questRaidItems"));
        var questStashRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestStashItems", "questStashItems"));

        var rawItems = (IEnumerable?)inventoryItems ?? ProfileValueReader.GetObject(inventory, "Items", "items") as IEnumerable;
        if (rawItems is null)
        {
            return (EmptySnapshot, null);
        }

        var (allItems, itemsById, childrenByParentId) = IndexInventoryItems(rawItems);
        if (allItems.Count == 0)
        {
            return (EmptySnapshot, null);
        }

        var equippedWeapons = new List<EquippedWeaponSnapshotDto>();
        var equippedGear = new List<LoadoutItemRefDto>();
        var carriedTotals = new Dictionary<string, CarriedAccumulator>(StringComparer.OrdinalIgnoreCase);
        var equippedItemIds = collectEquippedIds ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;

        if (!string.IsNullOrEmpty(equipmentRootId)
            && childrenByParentId.TryGetValue(equipmentRootId, out var equipmentChildren))
        {
            ExtractEquipmentBranches(
                equipmentChildren,
                childrenByParentId,
                displayNameResolver,
                equippedWeapons,
                equippedGear,
                carriedTotals,
                equippedItemIds);
        }

        var sortedWeapons = equippedWeapons
            .OrderBy(static weapon => WeaponSlotRanks.GetValueOrDefault(weapon.SlotId, int.MaxValue))
            .ThenBy(static weapon => weapon.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var sortedCarried = carriedTotals
            .Select(entry =>
            {
                var label = ResolveLabel(entry.Key, displayNameResolver);
                return new CarriedLoadoutItemDto(
                    entry.Key,
                    label,
                    ClampToInt(entry.Value.Count),
                    ClampToInt(entry.Value.FirCount),
                    ClampToInt(entry.Value.InSecuredContainerCount));
            })
            .OrderBy(static item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var (questRaidItems, questStashItems) = ExtractQuestInventoryItems(
            allItems,
            itemsById,
            questRaidRootId,
            questStashRootId,
            displayNameResolver);

        var snapshot = new PmcLoadoutSnapshotDto(
            sortedWeapons,
            equippedGear,
            sortedCarried,
            questRaidItems,
            questStashItems);
        return (snapshot, equippedItemIds);
    }

    private static (
        List<InventoryItemEntry> AllItems,
        Dictionary<string, InventoryItemEntry> ItemsById,
        Dictionary<string, List<InventoryItemEntry>> ChildrenByParentId) IndexInventoryItems(IEnumerable rawItems)
    {
        var allItems = new List<InventoryItemEntry>();
        var itemsById = new Dictionary<string, InventoryItemEntry>(StringComparer.OrdinalIgnoreCase);
        var childrenByParentId = new Dictionary<string, List<InventoryItemEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var itemObj in rawItems)
        {
            if (itemObj is null)
            {
                continue;
            }

            var id = NormalizeToken(ProfileValueReader.GetString(itemObj, "Id", "_id", "id")) ?? string.Empty;
            var templateId = NormalizeToken(ProfileValueReader.GetString(itemObj, "Template", "_tpl", "Tpl", "tpl")) ?? string.Empty;
            var parentId = NormalizeToken(ProfileValueReader.GetString(itemObj, "ParentId", "parentId"));
            var slotId = NormalizeToken(ProfileValueReader.GetString(itemObj, "SlotId", "slotId"));

            var upd = ProfileValueReader.GetObject(itemObj, "upd", "Upd", "UPD");
            var stack = ProfileValueReader.GetLong(upd, "StackObjectsCount", "stackObjectsCount");
            if (stack < 1)
            {
                stack = 1;
            }

            var foundInRaid = ProfileValueReader.TryGetBool(upd, "SpawnedInSession", "spawnedInSession") ?? false;
            var entry = new InventoryItemEntry(id, templateId, parentId, slotId, stack, foundInRaid);
            allItems.Add(entry);

            if (!string.IsNullOrEmpty(id))
            {
                itemsById.TryAdd(id, entry);
            }

            if (!string.IsNullOrEmpty(parentId))
            {
                if (!childrenByParentId.TryGetValue(parentId, out var children))
                {
                    children = new List<InventoryItemEntry>(4);
                    childrenByParentId[parentId] = children;
                }

                children.Add(entry);
            }
        }

        return (allItems, itemsById, childrenByParentId);
    }

    private static void ExtractEquipmentBranches(
        List<InventoryItemEntry> equipmentChildren,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        SptDisplayNameResolver? displayNameResolver,
        List<EquippedWeaponSnapshotDto> equippedWeapons,
        List<LoadoutItemRefDto> equippedGear,
        Dictionary<string, CarriedAccumulator> carriedTotals,
        HashSet<string>? equippedItemIds)
    {
        var gearItems = new List<InventoryItemEntry>();

        foreach (var child in equipmentChildren)
        {
            if (string.IsNullOrEmpty(child.SlotId))
            {
                continue;
            }

            if (WeaponSlotRanks.ContainsKey(child.SlotId))
            {
                if (!string.IsNullOrEmpty(child.Id))
                {
                    equippedItemIds?.Add(child.Id);
                }

                if (!string.IsNullOrEmpty(child.TemplateId))
                {
                    var canonicalSlot = WeaponSlotOrder[WeaponSlotRanks[child.SlotId]];
                    var attachedMods = CollectAttachedWeaponMods(child, childrenByParentId, displayNameResolver, equippedItemIds);
                    equippedWeapons.Add(new EquippedWeaponSnapshotDto(
                        canonicalSlot,
                        child.TemplateId,
                        ResolveLabel(child.TemplateId, displayNameResolver),
                        attachedMods));
                }
                else if (equippedItemIds is not null)
                {
                    CollectAttachedWeaponMods(child, childrenByParentId, displayNameResolver, equippedItemIds);
                }

                continue;
            }

            if (GearSlotRanks.ContainsKey(child.SlotId))
            {
                gearItems.Add(child);
            }

            if (string.Equals(child.SlotId, "Pockets", StringComparison.OrdinalIgnoreCase)
                || string.Equals(child.SlotId, "Backpack", StringComparison.OrdinalIgnoreCase))
            {
                AccumulateContainerDescendants(child, childrenByParentId, isSecuredContainer: false, carriedTotals);
            }
            else if (string.Equals(child.SlotId, "SecuredContainer", StringComparison.OrdinalIgnoreCase))
            {
                AccumulateContainerDescendants(child, childrenByParentId, isSecuredContainer: true, carriedTotals);
            }
            else if (string.Equals(child.SlotId, "TacticalVest", StringComparison.OrdinalIgnoreCase))
            {
                AccumulateTacticalVestCargo(child, childrenByParentId, carriedTotals);
            }
        }

        foreach (var gear in gearItems
                     .OrderBy(static item => GearSlotRanks.GetValueOrDefault(item.SlotId!, int.MaxValue))
                     .ThenBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(gear.TemplateId))
            {
                var canonicalGearSlot = GearSlotOrder[GearSlotRanks[gear.SlotId!]];
                equippedGear.Add(new LoadoutItemRefDto(
                    gear.TemplateId,
                    ResolveLabel(gear.TemplateId, displayNameResolver),
                    canonicalGearSlot));
            }

            if (string.IsNullOrEmpty(gear.Id))
            {
                continue;
            }

            equippedItemIds?.Add(gear.Id);

            if (AccessoryParentGearSlots.Contains(gear.SlotId!))
            {
                var accessories = CollectMountedAccessories(gear, childrenByParentId, displayNameResolver, equippedItemIds);
                equippedGear.AddRange(accessories);
            }

            if (equippedItemIds is not null)
            {
                CollectArmorInsertIds(gear.Id, childrenByParentId, equippedItemIds);
            }
        }
    }

    private static IReadOnlyList<LoadoutItemRefDto> CollectAttachedWeaponMods(
        InventoryItemEntry weapon,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        SptDisplayNameResolver? displayNameResolver,
        HashSet<string>? equippedItemIds)
    {
        if (string.IsNullOrEmpty(weapon.Id))
        {
            return Array.Empty<LoadoutItemRefDto>();
        }

        var modTemplates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TraverseDescendants(
            weapon.Id,
            childrenByParentId,
            static _ => true,
            descendant =>
            {
                if (!string.IsNullOrEmpty(descendant.Id))
                {
                    equippedItemIds?.Add(descendant.Id);
                }

                if (!string.IsNullOrEmpty(descendant.TemplateId))
                {
                    modTemplates.Add(descendant.TemplateId);
                }
            });

        if (modTemplates.Count == 0)
        {
            return Array.Empty<LoadoutItemRefDto>();
        }

        return modTemplates
            .Select(tpl => new LoadoutItemRefDto(tpl, ResolveLabel(tpl, displayNameResolver)))
            .OrderBy(static mod => mod.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static mod => mod.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static List<LoadoutItemRefDto> CollectMountedAccessories(
        InventoryItemEntry parentGear,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        SptDisplayNameResolver? displayNameResolver,
        HashSet<string>? equippedItemIds)
    {
        var accessories = new List<LoadoutItemRefDto>();
        TraverseDescendants(
            parentGear.Id,
            childrenByParentId,
            static item => !IsArmorInsertSlot(item.SlotId),
            descendant =>
            {
                if (!string.IsNullOrEmpty(descendant.SlotId)
                    && descendant.SlotId.StartsWith("mod_", StringComparison.OrdinalIgnoreCase)
                    && !IsArmorInsertSlot(descendant.SlotId))
                {
                    if (!string.IsNullOrEmpty(descendant.Id))
                    {
                        equippedItemIds?.Add(descendant.Id);
                        if (equippedItemIds is not null)
                        {
                            CollectArmorInsertIds(descendant.Id, childrenByParentId, equippedItemIds);
                        }
                    }

                    if (!string.IsNullOrEmpty(descendant.TemplateId))
                    {
                        accessories.Add(new LoadoutItemRefDto(
                            descendant.TemplateId,
                            ResolveLabel(descendant.TemplateId, displayNameResolver),
                            descendant.SlotId));
                    }
                }
            });

        accessories.Sort(static (left, right) =>
        {
            var slotCmp = StringComparer.OrdinalIgnoreCase.Compare(left.SlotId ?? string.Empty, right.SlotId ?? string.Empty);
            if (slotCmp != 0)
            {
                return slotCmp;
            }

            var labelCmp = StringComparer.OrdinalIgnoreCase.Compare(left.Label, right.Label);
            return labelCmp != 0
                ? labelCmp
                : StringComparer.OrdinalIgnoreCase.Compare(left.TemplateId, right.TemplateId);
        });

        return accessories;
    }

    private static void CollectArmorInsertIds(
        string rootId,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        HashSet<string> equippedItemIds)
    {
        TraverseDescendants(
            rootId,
            childrenByParentId,
            static item => IsArmorInsertSlot(item.SlotId),
            descendant =>
            {
                if (!string.IsNullOrEmpty(descendant.Id))
                {
                    equippedItemIds.Add(descendant.Id);
                }
            });
    }

    private static void AccumulateContainerDescendants(
        InventoryItemEntry container,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        bool isSecuredContainer,
        Dictionary<string, CarriedAccumulator> carriedTotals)
    {
        if (string.IsNullOrEmpty(container.Id))
        {
            return;
        }

        TraverseDescendants(
            container.Id,
            childrenByParentId,
            static _ => true,
            descendant => AddCarriedItem(descendant, isSecuredContainer, carriedTotals));
    }

    private static void AccumulateTacticalVestCargo(
        InventoryItemEntry tacticalVest,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        Dictionary<string, CarriedAccumulator> carriedTotals)
    {
        if (string.IsNullOrEmpty(tacticalVest.Id)
            || !childrenByParentId.TryGetValue(tacticalVest.Id, out var directChildren))
        {
            return;
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tacticalVest.Id };
        var queue = new Queue<(string ItemId, int Depth)>();

        foreach (var directChild in directChildren)
        {
            if (IsArmorInsertSlot(directChild.SlotId))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(directChild.Id) && !visited.Add(directChild.Id))
            {
                continue;
            }

            AddCarriedItem(directChild, isSecuredContainer: false, carriedTotals);
            if (!string.IsNullOrEmpty(directChild.Id))
            {
                queue.Enqueue((directChild.Id, 1));
            }
        }

        while (queue.Count > 0)
        {
            var (currentId, depth) = queue.Dequeue();
            if (depth >= MaxTraversalDepth || !childrenByParentId.TryGetValue(currentId, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (!string.IsNullOrEmpty(child.Id) && !visited.Add(child.Id))
                {
                    continue;
                }

                AddCarriedItem(child, isSecuredContainer: false, carriedTotals);
                if (!string.IsNullOrEmpty(child.Id))
                {
                    queue.Enqueue((child.Id, depth + 1));
                }
            }
        }
    }

    private static void TraverseDescendants(
        string rootId,
        Dictionary<string, List<InventoryItemEntry>> childrenByParentId,
        Func<InventoryItemEntry, bool> shouldVisitChild,
        Action<InventoryItemEntry> onDescendant)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootId };
        var queue = new Queue<(string ItemId, int Depth)>();
        queue.Enqueue((rootId, 0));

        while (queue.Count > 0)
        {
            var (currentId, depth) = queue.Dequeue();
            if (depth >= MaxTraversalDepth || !childrenByParentId.TryGetValue(currentId, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (!shouldVisitChild(child))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(child.Id) && !visited.Add(child.Id))
                {
                    continue;
                }

                onDescendant(child);
                if (!string.IsNullOrEmpty(child.Id))
                {
                    queue.Enqueue((child.Id, depth + 1));
                }
            }
        }
    }

    private static void AddCarriedItem(
        InventoryItemEntry item,
        bool isSecuredContainer,
        Dictionary<string, CarriedAccumulator> carriedTotals)
    {
        if (string.IsNullOrEmpty(item.TemplateId))
        {
            return;
        }

        carriedTotals.TryGetValue(item.TemplateId, out var acc);
        acc.Count += item.StackCount;
        if (item.FoundInRaid)
        {
            acc.FirCount += item.StackCount;
        }

        if (isSecuredContainer)
        {
            acc.InSecuredContainerCount += item.StackCount;
        }

        carriedTotals[item.TemplateId] = acc;
    }

    private static (
        IReadOnlyList<QuestInventoryItemDto> QuestRaidItems,
        IReadOnlyList<QuestInventoryItemDto> QuestStashItems) ExtractQuestInventoryItems(
        List<InventoryItemEntry> allItems,
        Dictionary<string, InventoryItemEntry> itemsById,
        string? questRaidRootId,
        string? questStashRootId,
        SptDisplayNameResolver? displayNameResolver)
    {
        if (string.IsNullOrEmpty(questRaidRootId) && string.IsNullOrEmpty(questStashRootId))
        {
            return (Array.Empty<QuestInventoryItemDto>(), Array.Empty<QuestInventoryItemDto>());
        }

        var questRaidItems = new List<QuestInventoryItemDto>();
        var questStashItems = new List<QuestInventoryItemDto>();

        foreach (var entry in allItems)
        {
            if (string.IsNullOrEmpty(entry.TemplateId))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(questRaidRootId)
                && string.Equals(entry.Id, questRaidRootId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(questStashRootId)
                && string.Equals(entry.Id, questStashRootId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(entry.Id))
            {
                visited.Add(entry.Id);
            }

            var currentParentId = entry.ParentId;
            for (var depth = 0; depth < MaxTraversalDepth && !string.IsNullOrEmpty(currentParentId); depth++)
            {
                if (!string.IsNullOrEmpty(questRaidRootId)
                    && string.Equals(currentParentId, questRaidRootId, StringComparison.OrdinalIgnoreCase))
                {
                    questRaidItems.Add(new QuestInventoryItemDto(
                        entry.Id,
                        entry.TemplateId,
                        ResolveLabel(entry.TemplateId, displayNameResolver)));
                    break;
                }

                if (!string.IsNullOrEmpty(questStashRootId)
                    && string.Equals(currentParentId, questStashRootId, StringComparison.OrdinalIgnoreCase))
                {
                    questStashItems.Add(new QuestInventoryItemDto(
                        entry.Id,
                        entry.TemplateId,
                        ResolveLabel(entry.TemplateId, displayNameResolver)));
                    break;
                }

                if (!visited.Add(currentParentId) || !itemsById.TryGetValue(currentParentId, out var parentEntry))
                {
                    break;
                }

                currentParentId = parentEntry.ParentId;
            }
        }

        return (SortQuestInventoryItems(questRaidItems), SortQuestInventoryItems(questStashItems));
    }

    private static IReadOnlyList<QuestInventoryItemDto> SortQuestInventoryItems(List<QuestInventoryItemDto> items)
    {
        if (items.Count == 0)
        {
            return Array.Empty<QuestInventoryItemDto>();
        }

        return items
            .OrderBy(static item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.ItemId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsArmorInsertSlot(string? slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        return slotId.StartsWith("Soft_armor_", StringComparison.OrdinalIgnoreCase)
            || slotId.EndsWith("_plate", StringComparison.OrdinalIgnoreCase)
            || slotId.StartsWith("Plate_", StringComparison.OrdinalIgnoreCase)
            || ArmorInsertExactSlotIds.Contains(slotId);
    }

    private static string ResolveLabel(string templateId, SptDisplayNameResolver? displayNameResolver)
    {
        if (displayNameResolver is null)
        {
            return templateId;
        }

        var resolved = displayNameResolver.ItemNameOrTpl(templateId);
        return string.IsNullOrWhiteSpace(resolved) ? templateId : resolved;
    }

    private static string? NormalizeToken(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int ClampToInt(long value)
        => (int)Math.Clamp(value, 0L, int.MaxValue);

    private static Dictionary<string, int> BuildSlotRanks(string[] orderedSlots)
    {
        var ranks = new Dictionary<string, int>(orderedSlots.Length, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < orderedSlots.Length; i++)
        {
            ranks[orderedSlots[i]] = i;
        }

        return ranks;
    }

    private sealed record InventoryItemEntry(
        string Id,
        string TemplateId,
        string? ParentId,
        string? SlotId,
        long StackCount,
        bool FoundInRaid);

    private struct CarriedAccumulator
    {
        public long Count;
        public long FirCount;
        public long InSecuredContainerCount;
    }
}
