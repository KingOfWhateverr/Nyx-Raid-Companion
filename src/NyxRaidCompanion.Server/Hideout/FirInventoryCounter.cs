using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class FirInventoryCounter
{
    public (IReadOnlyDictionary<string, int> TotalByTpl, IReadOnlyDictionary<string, int> FirByTpl) CountStacksByTpl(object? inventoryItems)
        => CountStacksByTpl(inventoryItems is IEnumerable items ? items.Cast<object>() : [], null);

    public (IReadOnlyDictionary<string, int> TotalByTpl, IReadOnlyDictionary<string, int> FirByTpl) CountStacksByTpl(
        IEnumerable<object> items, FrozenSet<string>? relevantTemplateIds)
    {
        var totalByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var parsed = item as ParsedInventoryItem;
            var tpl = parsed?.TemplateId ?? PmcProfileReader.GetTemplateId(item);
            if (tpl.Length == 0 || (relevantTemplateIds is not null && !relevantTemplateIds.Contains(tpl)))
            {
                continue;
            }

            var (stack, spawned) = parsed is null
                ? PmcProfileReader.ReadStack(ProfileValueReader.GetObject(item, "Upd"))
                : (parsed.StackCount, parsed.FoundInRaid);
            var cappedStack = Math.Min(int.MaxValue, stack);
            AddCapped(totalByTpl, tpl, cappedStack);
            if (spawned)
            {
                AddCapped(firByTpl, tpl, cappedStack);
            }
        }

        return (totalByTpl, firByTpl);
    }

    internal (IReadOnlyDictionary<string, int> TotalByTpl, IReadOnlyDictionary<string, int> FirByTpl) CountStacksByTpl(
        ParsedPmcInventory inventory,
        FrozenSet<string>? relevantTemplateIds)
    {
        var totalByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in inventory.Items)
        {
            var tpl = item.TemplateId;
            if (tpl.Length == 0 || (relevantTemplateIds is not null && !relevantTemplateIds.Contains(tpl)))
            {
                continue;
            }

            if (!inventory.IsWithinSpendableScope(item))
            {
                continue;
            }

            var cappedStack = Math.Min(int.MaxValue, item.StackCount);
            AddCapped(totalByTpl, tpl, cappedStack);
            if (item.FoundInRaid)
            {
                AddCapped(firByTpl, tpl, cappedStack);
            }
        }

        return (totalByTpl, firByTpl);
    }

    private static void AddCapped(Dictionary<string, int> map, string tpl, long delta)
    {
        map.TryGetValue(tpl, out var current);
        map[tpl] = (int)Math.Min(int.MaxValue, (long)current + delta);
    }
}
