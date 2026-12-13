using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class ProfileInventoryCounter
{
    private readonly SptItemTemplateCatalog? _itemTemplateCatalog;

    public ProfileInventoryCounter(SptItemTemplateCatalog? itemTemplateCatalog = null)
    {
        _itemTemplateCatalog = itemTemplateCatalog;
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
        var counts = new Dictionary<InventoryStackKey, (long TotalCount, long EquippedCount)>();
        foreach (var item in inventory.Items)
        {
            var templateId = item.TemplateId;
            if (string.IsNullOrWhiteSpace(templateId) || !relevantTemplateIds.Contains(templateId))
            {
                continue;
            }

            var isEquipped = equippedItemIds is not null && item.Id.Length > 0 && equippedItemIds.Contains(item.Id);
            var upd = item.Upd;
            var stack = item.StackCount;
            var foundInRaid = item.FoundInRaid;
            var dogtag = ProfileValueReader.GetObject(upd, "Dogtag", "dogtag");
            var dogtagLevel = ProfileValueReader.TryGetInt(dogtag, "Level", "level");
            var repairable = ProfileValueReader.GetObject(upd, "Repairable", "repairable");
            var durability = ProfileValueReader.TryGetDouble(repairable, "Durability", "durability");
            var maxDurability = ProfileValueReader.TryGetDouble(repairable, "MaxDurability", "maxDurability");
            double? durabilityPercent = null;
            if (durability.HasValue)
            {
                double? effectiveMaxDurability =
                    (templateCatalog is not null
                     && templateCatalog.TryGetTemplateMaxDurability(templateId, out var templateMaxDurability)
                     && templateMaxDurability > 0d)
                        ? templateMaxDurability
                        : maxDurability;
                if (effectiveMaxDurability is > 0)
                {
                    durabilityPercent = Math.Clamp((durability.Value / effectiveMaxDurability.Value) * 100d, 0d, 100d);
                }
            }
            var recodable = ProfileValueReader.GetObject(upd, "RecodableComponent", "recodableComponent");
            var isEncoded = ProfileValueReader.TryGetBool(recodable, "IsEncoded", "isEncoded");

            var key = new InventoryStackKey(
                templateId,
                foundInRaid,
                dogtagLevel,
                durabilityPercent,
                isEncoded);
            counts.TryGetValue(key, out var current);
            counts[key] = (
                current.TotalCount + stack,
                current.EquippedCount + (isEquipped ? stack : 0L));
        }

        return counts
            .Select(static entry => new RequiredItemInventoryStackDto(
                entry.Key.TemplateId,
                entry.Value.TotalCount,
                entry.Key.FoundInRaid,
                entry.Key.DogtagLevel,
                entry.Key.DurabilityPercent,
                entry.Key.IsEncoded,
                EquippedCount: entry.Value.EquippedCount))
            .OrderBy(static item => item.TemplateId, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(static item => item.FoundInRaid)
            .ThenBy(static item => item.DogtagLevel)
            .ThenBy(static item => item.DurabilityPercent)
            .ThenBy(static item => item.IsEncoded)
            .ToArray();
    }

    private readonly record struct InventoryStackKey(
        string TemplateId,
        bool FoundInRaid,
        int? DogtagLevel,
        double? DurabilityPercent,
        bool? IsEncoded);
}
