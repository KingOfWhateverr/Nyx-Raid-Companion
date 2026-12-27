using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class ProfileInventoryCounter
{
    private const string BearDogtagTemplateId = "59f32bb586f774757e1e8442";
    private const string UsecDogtagTemplateId = "59f32c3b86f77472a31742f0";

    private readonly SptItemTemplateCatalog? _itemTemplateCatalog;

    private readonly TemplateTable? _templates;

    public ProfileInventoryCounter(SptItemTemplateCatalog? itemTemplateCatalog = null, TemplateTable? templates = null)
    {
        _itemTemplateCatalog = itemTemplateCatalog;
        _templates = templates;
    }

    public IReadOnlyList<RequiredItemInventoryStackDto> CountRelevantItems(
        object? inventoryItems,
        IReadOnlySet<string> relevantTemplateIds)
        => CountRelevantItems(inventoryItems, relevantTemplateIds, _itemTemplateCatalog, equippedItemIds: null);

    public IReadOnlyList<RequiredItemInventoryStackDto> CountRelevantItems(
        object? inventoryItems,
        IReadOnlySet<string> relevantTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog)
        => CountRelevantItems(inventoryItems, relevantTemplateIds, itemTemplateCatalog, equippedItemIds: null);

    public IReadOnlyList<RequiredItemInventoryStackDto> CountRelevantItems(
        object? inventoryItems,
        IReadOnlySet<string> relevantTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog,
        IReadOnlySet<string>? equippedItemIds)
    {
        ArgumentNullException.ThrowIfNull(relevantTemplateIds);
        if (relevantTemplateIds.Count == 0)
        {
            return [];
        }

        return CountRelevantItems(PmcProfileReader.MaterializeInventoryItems(inventoryItems),
            relevantTemplateIds, itemTemplateCatalog, equippedItemIds);
    }

    internal IReadOnlyList<RequiredItemInventoryStackDto> CountRelevantItems(
        ParsedPmcInventory inventory,
        IReadOnlySet<string> relevantTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog,
        IReadOnlySet<string>? equippedItemIds)
    {
        var templateCatalog = itemTemplateCatalog ?? _itemTemplateCatalog;
        var counts = new Dictionary<InventoryStackKey, (long TotalCount, long EquippedCount, long CarriedCount)>();
        foreach (var item in inventory.Items)
        {
            var templateId = item.TemplateId;
            if (string.IsNullOrWhiteSpace(templateId) || !relevantTemplateIds.Contains(templateId))
            {
                continue;
            }

            var location = inventory.GetGeneralLocation(item);
            if (location == InventoryLocation.Excluded)
            {
                continue;
            }

            var isEquipped = equippedItemIds is not null && item.Id.Length > 0 && equippedItemIds.Contains(item.Id);
            var isCarried = location is InventoryLocation.Carried or InventoryLocation.SecuredContainer;
            var upd = item.Upd;
            var stack = item.StackCount;
            var foundInRaid = item.FoundInRaid;
            var dogtag = ProfileValueReader.GetObject(upd, "Dogtag", "dogtag");
            var dogtagLevel = ProfileValueReader.TryGetInt(dogtag, "Level", "level");
            var dogtagSide = ResolveDogtagSide(templateId, dogtag, templateCatalog);
            var durabilityPercent = ResolveDurabilityPercent(item, inventory, templateCatalog);
            var recodable = ProfileValueReader.GetObject(upd, "RecodableComponent", "recodableComponent");
            var isEncoded = ProfileValueReader.TryGetBool(recodable, "IsEncoded", "isEncoded");

            var key = new InventoryStackKey(
                templateId,
                foundInRaid,
                dogtagLevel,
                durabilityPercent,
                isEncoded,
                dogtagSide);
            counts.TryGetValue(key, out var current);
            counts[key] = (
                current.TotalCount + stack,
                current.EquippedCount + (isEquipped ? stack : 0L),
                current.CarriedCount + (isCarried ? stack : 0L));
        }

        return counts
            .Select(static entry => new RequiredItemInventoryStackDto(
                entry.Key.TemplateId,
                entry.Value.TotalCount,
                entry.Key.FoundInRaid,
                entry.Key.DogtagLevel,
                entry.Key.DurabilityPercent,
                entry.Key.IsEncoded,
                EquippedCount: entry.Value.EquippedCount,
                DogtagSide: entry.Key.DogtagSide,
                CarriedCount: entry.Value.CarriedCount))
            .OrderBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(static item => item.FoundInRaid)
            .ThenBy(static item => item.DogtagLevel)
            .ThenBy(static item => item.DogtagSide, StringComparer.Ordinal)
            .ThenBy(static item => item.DurabilityPercent)
            .ThenBy(static item => item.IsEncoded)
            .ToArray();
    }

    private static string? ResolveDogtagSide(string templateId, object? dogtag, SptItemTemplateCatalog? templates)
    {
        if (templateId.Equals(BearDogtagTemplateId, StringComparison.OrdinalIgnoreCase))
        {
            return "BEAR";
        }

        if (templateId.Equals(UsecDogtagTemplateId, StringComparison.OrdinalIgnoreCase))
        {
            return "USEC";
        }

        var side = ProfileValueReader.GetString(dogtag, "Side", "side");
        var name = templates?.TryGet(templateId, out var metadata) == true ? metadata.InternalName : null;
        if (string.Equals(side, "BEAR", StringComparison.OrdinalIgnoreCase)
            || name?.Contains("dogtags_bear", StringComparison.OrdinalIgnoreCase) == true)
        {
            return "BEAR";
        }

        return string.Equals(side, "USEC", StringComparison.OrdinalIgnoreCase)
            || name?.Contains("dogtags_usec", StringComparison.OrdinalIgnoreCase) == true ? "USEC" : null;
    }

    private double? ResolveDurabilityPercent(
        ParsedInventoryItem item,
        ParsedPmcInventory inventory,
        SptItemTemplateCatalog? templateCatalog)
    {
        var repairable = ProfileValueReader.GetObject(item.Upd, "Repairable", "repairable");
        if (repairable is not null)
        {
            var max = templateCatalog?.TryGetTemplateMaxDurability(item.TemplateId, out var templateMax) == true
                ? templateMax
                : ProfileValueReader.TryGetDouble(repairable, "MaxDurability");
            return GetPercentage(ProfileValueReader.TryGetDouble(repairable, "Durability"), max);
        }

        if (GetTemplateProperties(item.TemplateId) is { } properties)
        {
            var medKit = ProfileValueReader.GetObject(item.Upd, "MedKit");
            var medPercent = GetPercentage(ProfileValueReader.TryGetDouble(medKit, "HpResource"), properties.MaxHpResource);
            var repairKit = ProfileValueReader.GetObject(item.Upd, "RepairKit");
            var repairPercent = GetPercentage(ProfileValueReader.TryGetDouble(repairKit, "Resource"), properties.MaxRepairResource);
            if (medPercent.HasValue || repairPercent.HasValue)
            {
                return medPercent ?? repairPercent;
            }
        }

        return GetArmorInsertPercentage(item, inventory.ChildrenByParentId, templateCatalog);
    }

    private TemplateItemProperties? GetTemplateProperties(string templateId)
        => _templates is not null && MongoId.IsValidMongoId(templateId)
            && _templates.Items.TryGetValue(new MongoId(templateId.ToLowerInvariant()), out var template)
            ? template?.Properties
            : null;

    private double? GetArmorInsertPercentage(
        ParsedInventoryItem root,
        Dictionary<string, List<ParsedInventoryItem>> childrenByParentId,
        SptItemTemplateCatalog? templates)
    {
        if (string.IsNullOrEmpty(root.Id) || !childrenByParentId.ContainsKey(root.Id))
        {
            return null;
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.Id };
        var pending = new Stack<ParsedInventoryItem>();
        pending.Push(root);
        var sum = 0d;
        var maxSum = 0d;
        while (pending.TryPop(out var parent))
        {
            if (!childrenByParentId.TryGetValue(parent.Id, out var children))
            {
                continue;
            }

            var grids = GetTemplateProperties(parent.TemplateId)?.Grids;
            foreach (var child in children)
            {
                // A plate in the rig's storage grid isn't mounted to that rig.
                if (grids?.Any(grid => string.Equals(grid.Name, child.SlotId, StringComparison.OrdinalIgnoreCase)) == true
                    || (child.Id.Length > 0 && !visited.Add(child.Id)))
                {
                    continue;
                }

                if (child.Id.Length > 0)
                {
                    pending.Push(child);
                }

                if (!PmcLoadoutSnapshotExtractor.IsArmorInsertSlot(child.SlotId))
                {
                    continue;
                }

                var repairable = ProfileValueReader.GetObject(child.Upd, "Repairable", "repairable");
                var current = ProfileValueReader.TryGetDouble(repairable, "Durability", "durability");
                var max = templates?.TryGetTemplateMaxDurability(child.TemplateId, out var templateMax) == true && templateMax > 0
                    ? templateMax
                    : ProfileValueReader.TryGetDouble(repairable, "MaxDurability", "maxDurability");

                if (current is double value && double.IsFinite(value) && max is > 0 && double.IsFinite(max.Value))
                {
                    sum += Math.Clamp(value, 0d, max.Value);
                    maxSum += max.Value;
                }
            }
        }

        return GetPercentage(sum, maxSum);
    }

    private static double? GetPercentage(double? current, double? max)
        => current is double value && double.IsFinite(value) && max is > 0 && double.IsFinite(max.Value)
            ? Math.Clamp(value / max.Value * 100d, 0d, 100d)
            : null;

    private readonly record struct InventoryStackKey(
        string TemplateId,
        bool FoundInRaid,
        int? DogtagLevel,
        double? DurabilityPercent,
        bool? IsEncoded,
        string? DogtagSide);
}
