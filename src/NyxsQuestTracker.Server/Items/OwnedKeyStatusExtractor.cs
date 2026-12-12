using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Util;

namespace NyxsQuestTracker.Server.Items;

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

        var inventory = ProfileValueReader.GetObject(pmc, "Inventory", "inventory");
        if (inventory is null)
        {
            return Array.Empty<OwnedKeyStatusDto>();
        }

        var equipmentRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "Equipment", "equipment"));
        var questRaidRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestRaidItems", "questRaidItems"));
        var questStashRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestStashItems", "questStashItems"));

        var rawItems = (IEnumerable?)inventoryItems ?? ProfileValueReader.GetObject(inventory, "Items", "items") as IEnumerable;
        if (rawItems is null)
        {
            return Array.Empty<OwnedKeyStatusDto>();
        }

        var itemsById = new Dictionary<string, IndexedKeyItem>(StringComparer.OrdinalIgnoreCase);
        var candidateKeys = new List<IndexedKeyItem>();

        foreach (var raw in rawItems)
        {
            if (raw is null)
            {
                continue;
            }

            var id = NormalizeToken(ProfileValueReader.GetString(raw, "Id", "_id", "id")) ?? string.Empty;
            var tpl = NormalizeToken(ProfileValueReader.GetString(raw, "Template", "_tpl", "Tpl", "tpl")) ?? string.Empty;
            var parentId = NormalizeToken(ProfileValueReader.GetString(raw, "ParentId", "parentId"));
            var slotId = NormalizeToken(ProfileValueReader.GetString(raw, "SlotId", "slotId"));

            int? numberOfUsages = null;
            if (!string.IsNullOrEmpty(tpl) && keyTemplateIds.Contains(tpl))
            {
                var upd = ProfileValueReader.GetObject(raw, "upd", "Upd", "UPD");
                var keyUpd = ProfileValueReader.GetObject(upd, "Key", "key");
                numberOfUsages = ProfileValueReader.TryGetInt(keyUpd, "NumberOfUsages", "numberOfUsages");
            }

            var indexed = new IndexedKeyItem(id, tpl, parentId, slotId, numberOfUsages);
            if (!string.IsNullOrEmpty(id))
            {
                itemsById.TryAdd(id, indexed);
            }

            if (!string.IsNullOrEmpty(tpl) && keyTemplateIds.Contains(tpl))
            {
                candidateKeys.Add(indexed);
            }
        }

        if (candidateKeys.Count == 0)
        {
            return Array.Empty<OwnedKeyStatusDto>();
        }

        var accumulators = new Dictionary<string, KeyStatusAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var keyItem in candidateKeys)
        {
            var location = ClassifyLocation(
                keyItem,
                itemsById,
                equipmentRootId,
                questRaidRootId,
                questStashRootId);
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
                var used = Math.Max(0, keyItem.NumberOfUsages ?? 0);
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
        IndexedKeyItem item,
        IReadOnlyDictionary<string, IndexedKeyItem> itemsById,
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

    private static string? NormalizeToken(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private enum KeyLocation
    {
        Ignore,
        InPouch,
        Carried,
        InStash,
    }

    private sealed record IndexedKeyItem(
        string Id,
        string TemplateId,
        string? ParentId,
        string? SlotId,
        int? NumberOfUsages);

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
