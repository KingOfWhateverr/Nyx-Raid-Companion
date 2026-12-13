using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Items;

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
        => ExtractCore(PmcProfileReader.ReadInventory(pmc, inventoryItems), displayNameResolver, collectEquippedIds: false).Snapshot;

    public (PmcLoadoutSnapshotDto Snapshot, IReadOnlySet<string> EquippedItemIds) ExtractWithEquippedIds(
        object? pmc,
        IEnumerable<object?>? inventoryItems = null,
        SptDisplayNameResolver? displayNameResolver = null)
    {
        return ExtractWithEquippedIds(PmcProfileReader.ReadInventory(pmc, inventoryItems), displayNameResolver);
    }

    internal (PmcLoadoutSnapshotDto Snapshot, IReadOnlySet<string> EquippedItemIds) ExtractWithEquippedIds(
        ParsedPmcInventory inventory,
        SptDisplayNameResolver? displayNameResolver)
    {
        var (snapshot, equippedItemIds) = ExtractCore(inventory, displayNameResolver, collectEquippedIds: true);
        return (snapshot, equippedItemIds ?? EmptyEquippedItemIds);
    }

    private static (PmcLoadoutSnapshotDto Snapshot, HashSet<string>? EquippedItemIds) ExtractCore(
        ParsedPmcInventory inventory,
        SptDisplayNameResolver? displayNameResolver,
        bool collectEquippedIds)
    {
        var (equipmentRootId, taskRaidRootId, taskStashRootId, allItems, itemsById, childrenByParentId) = inventory;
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

        var (taskRaidItems, taskStashItems) = ExtractTaskInventoryItems(
            allItems,
            itemsById,
            taskRaidRootId,
            taskStashRootId,
            displayNameResolver);

        var snapshot = new PmcLoadoutSnapshotDto(
            sortedWeapons,
            equippedGear,
            sortedCarried,
            taskRaidItems,
            taskStashItems);
        return (snapshot, equippedItemIds);
    }

    private static void ExtractEquipmentBranches(
        List<ParsedInventoryItem> equipmentChildren,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
        SptDisplayNameResolver? displayNameResolver,
        List<EquippedWeaponSnapshotDto> equippedWeapons,
        List<LoadoutItemRefDto> equippedGear,
        Dictionary<string, CarriedAccumulator> carriedTotals,
        HashSet<string>? equippedItemIds)
    {
        var gearItems = new List<ParsedInventoryItem>();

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
        ParsedInventoryItem weapon,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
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
            static item => item.SlotId?.StartsWith("patron_in_weapon", StringComparison.OrdinalIgnoreCase) != true
                && !string.Equals(item.SlotId, "cartridges", StringComparison.OrdinalIgnoreCase),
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
        ParsedInventoryItem parentGear,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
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
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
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
        ParsedInventoryItem container,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
        bool isSecuredContainer,
        Dictionary<string, CarriedAccumulator> carriedTotals)
    {
        if (string.IsNullOrEmpty(container.Id))
        {
            return;
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { container.Id };
        var queue = new Queue<(string ItemId, int Depth, bool IsProtected)>();
        queue.Enqueue((container.Id, 0, isSecuredContainer));

        while (queue.Count > 0)
        {
            var (currentId, depth, isProtected) = queue.Dequeue();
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

                var childProtected = isProtected || IsSpecialSlot(child.SlotId);
                AddCarriedItem(child, childProtected, carriedTotals);
                if (!string.IsNullOrEmpty(child.Id))
                {
                    queue.Enqueue((child.Id, depth + 1, childProtected));
                }
            }
        }
    }

    private static void AccumulateTacticalVestCargo(
        ParsedInventoryItem tacticalVest,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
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
            if (IsArmorInsertSlot(directChild.SlotId) || IsSpecialSlot(directChild.SlotId))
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
                if (IsSpecialSlot(child.SlotId) || (!string.IsNullOrEmpty(child.Id) && !visited.Add(child.Id)))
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
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
        Func<ParsedInventoryItem, bool> shouldVisitChild,
        Action<ParsedInventoryItem> onDescendant)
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
        ParsedInventoryItem item,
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
        IReadOnlyList<TaskInventoryItemDto> TaskRaidItems,
        IReadOnlyList<TaskInventoryItemDto> TaskStashItems) ExtractTaskInventoryItems(
        List<ParsedInventoryItem> allItems,
        Dictionary<string, ParsedInventoryItem> itemsById,
        string? taskRaidRootId,
        string? taskStashRootId,
        SptDisplayNameResolver? displayNameResolver)
    {
        if (string.IsNullOrEmpty(taskRaidRootId) && string.IsNullOrEmpty(taskStashRootId))
        {
            return (Array.Empty<TaskInventoryItemDto>(), Array.Empty<TaskInventoryItemDto>());
        }

        var taskRaidItems = new List<TaskInventoryItemDto>();
        var taskStashItems = new List<TaskInventoryItemDto>();

        foreach (var entry in allItems)
        {
            if (string.IsNullOrEmpty(entry.TemplateId))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(taskRaidRootId)
                && string.Equals(entry.Id, taskRaidRootId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(taskStashRootId)
                && string.Equals(entry.Id, taskStashRootId, StringComparison.OrdinalIgnoreCase))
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
                if (!string.IsNullOrEmpty(taskRaidRootId)
                    && string.Equals(currentParentId, taskRaidRootId, StringComparison.OrdinalIgnoreCase))
                {
                    taskRaidItems.Add(new TaskInventoryItemDto(
                        entry.Id,
                        entry.TemplateId,
                        ResolveLabel(entry.TemplateId, displayNameResolver)));
                    break;
                }

                if (!string.IsNullOrEmpty(taskStashRootId)
                    && string.Equals(currentParentId, taskStashRootId, StringComparison.OrdinalIgnoreCase))
                {
                    taskStashItems.Add(new TaskInventoryItemDto(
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

        return (SortTaskInventoryItems(taskRaidItems), SortTaskInventoryItems(taskStashItems));
    }

    private static IReadOnlyList<TaskInventoryItemDto> SortTaskInventoryItems(List<TaskInventoryItemDto> items)
    {
        if (items.Count == 0)
        {
            return Array.Empty<TaskInventoryItemDto>();
        }

        return items
            .OrderBy(static item => item.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.ItemId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsSpecialSlot(string? slotId)
        => string.Equals(slotId, "SpecialSlot1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(slotId, "SpecialSlot2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(slotId, "SpecialSlot3", StringComparison.OrdinalIgnoreCase);

    internal static bool IsArmorInsertSlot(string? slotId)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        return slotId.StartsWith("Soft_armor_", StringComparison.OrdinalIgnoreCase)
            || slotId.StartsWith("Soft_insert", StringComparison.OrdinalIgnoreCase)
            || slotId.Equals("Plate", StringComparison.OrdinalIgnoreCase)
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

    private struct CarriedAccumulator
    {
        public long Count;
        public long FirCount;
        public long InSecuredContainerCount;
    }
}
