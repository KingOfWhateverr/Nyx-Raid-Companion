using System;
using System.Collections;
using System.Collections.Generic;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class FirInventoryCounter
{
    public IReadOnlyDictionary<string, int> CountFirStacksByTpl(object? inventoryItems)
        => CountStacksByTpl(inventoryItems).FirByTpl;

    public (IReadOnlyDictionary<string, int> TotalByTpl, IReadOnlyDictionary<string, int> FirByTpl) CountStacksByTpl(object? inventoryItems)
    {
        var totalByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firByTpl = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (inventoryItems is not IEnumerable enumerable)
        {
            return (totalByTpl, firByTpl);
        }

        foreach (var item in enumerable)
        {
            if (item is null)
            {
                continue;
            }

            var tpl = ProfileValueReader.GetString(item, "Template", "_tpl", "Tpl", "tpl")?.Trim();
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var upd = ProfileValueReader.GetObject(item, "upd", "Upd", "UPD");
            var stack = ProfileValueReader.TryGetLong(upd, "StackObjectsCount", "stackObjectsCount") ?? 1L;
            if (stack < 1L)
            {
                stack = 1L;
            }

            var cappedStack = Math.Min(int.MaxValue, stack);
            AddCapped(totalByTpl, tpl, cappedStack);

            // For now, FIR means upd.SpawnedInSession only.
            var spawned = ProfileValueReader.TryGetBool(upd, "SpawnedInSession", "spawnedInSession") ?? false;
            if (spawned)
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
