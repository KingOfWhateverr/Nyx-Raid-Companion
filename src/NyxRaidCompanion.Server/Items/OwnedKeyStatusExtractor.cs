using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;

namespace NyxRaidCompanion.Server.Items;

internal static class OwnedKeyStatusExtractor
{
    private const int MaxParentChainDepth = 32;

    internal static IReadOnlyList<OwnedKeyStatusDto> Extract(
        object? pmc,
        IEnumerable<object?>? inventoryItems,
        IReadOnlySet<string> keyTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog = null)
    {
        if (keyTemplateIds.Count == 0 || pmc is null)
        {
            return Array.Empty<OwnedKeyStatusDto>();
        }

        return Extract(PmcProfileReader.ReadInventory(pmc, inventoryItems), keyTemplateIds, itemTemplateCatalog);
    }

    internal static IReadOnlyList<OwnedKeyStatusDto> Extract(
        ParsedPmcInventory inventory,
        IReadOnlySet<string> keyTemplateIds,
        SptItemTemplateCatalog? itemTemplateCatalog)
    {
        var accumulators = new Dictionary<string, KeyStatusAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var keyItem in inventory.Items)
        {
            if (keyItem.TemplateId.Length == 0 || !keyTemplateIds.Contains(keyItem.TemplateId))
            {
                continue;
            }

            var location = ClassifyLocation(
                keyItem,
                inventory.ItemsById,
                inventory.EquipmentRootId,
                inventory.QuestRaidRootId,
                inventory.QuestStashRootId);
            if (location == KeyLocation.Ignore)
            {
                continue;
            }

            if (!accumulators.TryGetValue(keyItem.TemplateId, out var acc))
            {
                int? maxUses = itemTemplateCatalog is not null
                    && itemTemplateCatalog.TryGetKeyMaxUses(keyItem.TemplateId, out var catalogMax)
                    && catalogMax > 0
                        ? catalogMax
                        : null;
                acc = new KeyStatusAccumulator(keyItem.TemplateId, maxUses);
                accumulators[keyItem.TemplateId] = acc;
            }

            switch (location)
            {
                case KeyLocation.InPouch:
                    acc.InPouchCount++;
                    break;
                case KeyLocation.Carried:
                    acc.CarriedCount++;
                    break;
                case KeyLocation.InStash:
                    acc.InStashCount++;
                    break;
            }

            if (acc.MaxUses is { } max && max > 0)
            {
                var keyUpd = ProfileValueReader.GetObject(keyItem.Upd, "Key");
                var used = Math.Max(0, ProfileValueReader.GetInt(keyUpd, "NumberOfUsages"));
                var remaining = Math.Max(0, max - used);
                acc.BestRemainingUses = acc.BestRemainingUses.HasValue
                    ? Math.Max(acc.BestRemainingUses.Value, remaining)
                    : remaining;
            }
        }

        return accumulators.Values
            .OrderBy(static acc => acc.TemplateId, StringComparer.OrdinalIgnoreCase)
            .Select(static acc => new OwnedKeyStatusDto(
                acc.TemplateId,
                acc.InPouchCount,
                acc.InStashCount,
                acc.CarriedCount,
                acc.BestRemainingUses,
                acc.MaxUses))
            .ToArray();
    }

    private static KeyLocation ClassifyLocation(
        ParsedInventoryItem item,
        IReadOnlyDictionary<string, ParsedInventoryItem> itemsById,
        string? equipmentRootId,
        string? questRaidRootId,
        string? questStashRootId)
    {
        var current = item;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var depth = 0; depth < MaxParentChainDepth; depth++)
        {
            var parentId = current.ParentId;
            if (string.IsNullOrEmpty(parentId))
            {
                return KeyLocation.InStash;
            }

            if (!string.IsNullOrEmpty(questRaidRootId)
                && string.Equals(parentId, questRaidRootId, StringComparison.OrdinalIgnoreCase))
            {
                return KeyLocation.Ignore;
            }

            if (!string.IsNullOrEmpty(questStashRootId)
                && string.Equals(parentId, questStashRootId, StringComparison.OrdinalIgnoreCase))
            {
                return KeyLocation.Ignore;
            }

            if (!string.IsNullOrEmpty(equipmentRootId)
                && string.Equals(parentId, equipmentRootId, StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(current.SlotId, "SecuredContainer", StringComparison.OrdinalIgnoreCase)
                    ? KeyLocation.InPouch
                    : KeyLocation.Carried;
            }

            if (!visited.Add(parentId) || !itemsById.TryGetValue(parentId, out var parent))
            {
                return KeyLocation.InStash;
            }

            current = parent;
        }

        return KeyLocation.InStash;
    }

    private enum KeyLocation
    {
        Ignore,
        InPouch,
        Carried,
        InStash,
    }

    private sealed class KeyStatusAccumulator
    {
        public KeyStatusAccumulator(string templateId, int? maxUses)
        {
            TemplateId = templateId;
            MaxUses = maxUses;
        }

        public string TemplateId { get; }
        public int InPouchCount { get; set; }
        public int InStashCount { get; set; }
        public int CarriedCount { get; set; }
        public int? BestRemainingUses { get; set; }
        public int? MaxUses { get; }
    }
}
