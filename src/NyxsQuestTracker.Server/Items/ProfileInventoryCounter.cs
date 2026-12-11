using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Items;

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

        var templateCatalog = itemTemplateCatalog ?? _itemTemplateCatalog;
        var counts = new Dictionary<InventoryStackKey, (long TotalCount, long EquippedCount)>();
        if (inventoryItems is not IEnumerable enumerable || relevantTemplateIds.Count == 0)
        {
            return [];
        }

        foreach (var item in enumerable)
        {
            if (item is null)
            {
                continue;
            }

            var templateId = ProfileValueReader.GetString(item, "Template", "_tpl", "Tpl", "tpl")?.Trim();
            if (string.IsNullOrWhiteSpace(templateId) || !relevantTemplateIds.Contains(templateId))
            {
                continue;
            }

            var itemId = ProfileValueReader.GetString(item, "Id", "_id", "id")?.Trim();
            var isEquipped = equippedItemIds is not null
                && !string.IsNullOrWhiteSpace(itemId)
                && equippedItemIds.Contains(itemId);

            var upd = ProfileValueReader.GetObject(item, "upd", "Upd", "UPD");
            var stack = ProfileValueReader.GetLong(upd, "StackObjectsCount", "stackObjectsCount");
            if (stack < 1)
            {
                stack = 1;
            }

            var foundInRaid = ProfileValueReader.TryGetBool(upd, "SpawnedInSession", "spawnedInSession") ?? false;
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
