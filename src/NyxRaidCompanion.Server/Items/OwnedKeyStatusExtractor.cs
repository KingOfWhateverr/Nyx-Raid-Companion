using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;

namespace NyxRaidCompanion.Server.Items;

internal static class OwnedKeyStatusExtractor
{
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

            var location = inventory.GetGeneralLocation(keyItem);
            if (location == InventoryLocation.Excluded)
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

            int? remaining = null;
            if (acc.MaxUses is { } max && max > 0)
            {
                var keyUpd = ProfileValueReader.GetObject(keyItem.Upd, "Key", "key");
                var used = Math.Max(0, ProfileValueReader.GetInt(keyUpd, "NumberOfUsages", "numberOfUsages"));
                remaining = Math.Max(0, max - used);
                if (remaining == 0)
                {
                    acc.ExhaustedCount++;
                    continue;
                }
            }

            switch (location)
            {
                case InventoryLocation.SecuredContainer:
                    acc.InPouchCount++;
                    if (remaining.HasValue)
                    {
                        acc.PouchRemainingUses = acc.PouchRemainingUses.HasValue
                            ? Math.Max(acc.PouchRemainingUses.Value, remaining.Value)
                            : remaining.Value;
                    }
                    break;
                case InventoryLocation.Carried:
                    acc.CarriedCount++;
                    if (remaining.HasValue)
                    {
                        acc.CarriedRemainingUses = acc.CarriedRemainingUses.HasValue
                            ? Math.Max(acc.CarriedRemainingUses.Value, remaining.Value)
                            : remaining.Value;
                    }
                    break;
                case InventoryLocation.Stash:
                    acc.InStashCount++;
                    if (remaining.HasValue)
                    {
                        acc.StashRemainingUses = acc.StashRemainingUses.HasValue
                            ? Math.Max(acc.StashRemainingUses.Value, remaining.Value)
                            : remaining.Value;
                    }
                    break;
            }
        }

        return accumulators.Values
            .OrderBy(static acc => acc.TemplateId, StringComparer.OrdinalIgnoreCase)
            .Select(static acc => new OwnedKeyStatusDto(
                acc.TemplateId,
                acc.InPouchCount,
                acc.InStashCount,
                acc.CarriedCount,
                RemainingUses: acc.PouchRemainingUses
                    ?? acc.CarriedRemainingUses
                    ?? acc.StashRemainingUses
                    ?? (acc.ExhaustedCount > 0 ? 0 : null),
                MaxUses: acc.MaxUses,
                PouchRemainingUses: acc.PouchRemainingUses,
                CarriedRemainingUses: acc.CarriedRemainingUses,
                StashRemainingUses: acc.StashRemainingUses,
                ExhaustedCount: acc.ExhaustedCount))
            .ToArray();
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
        public int? PouchRemainingUses { get; set; }
        public int? CarriedRemainingUses { get; set; }
        public int? StashRemainingUses { get; set; }
        public int ExhaustedCount { get; set; }
        public int? MaxUses { get; }
    }
}
