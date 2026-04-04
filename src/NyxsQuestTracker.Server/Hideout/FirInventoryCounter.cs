using System;
using System.Collections;
using System.Collections.Generic;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Counts items in a profile inventory with a strict FIR-only rule:
/// only items with upd.SpawnedInSession == true contribute.
/// </summary>
[Injectable]
public sealed class FirInventoryCounter
{
    /// <summary>
    /// Counts found-in-raid stack quantities keyed by item template id.
    /// </summary>
    /// <param name="inventoryItems">Inventory item collection from profile PMC data.</param>
    public IReadOnlyDictionary<string, int> CountFirStacksByTpl(object? inventoryItems)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (inventoryItems is not IEnumerable enumerable)
        {
            return map;
        }

        foreach (var item in enumerable)
        {
            if (item is null)
            {
                continue;
            }

            var tpl = ProfileValueReader.GetString(item, "_tpl", "Tpl", "tpl");
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var upd = ProfileValueReader.GetObject(item, "upd", "Upd", "UPD");
            var spawned = ProfileValueReader.TryGetBool(upd, "SpawnedInSession", "spawnedInSession") ?? false;
            if (!spawned)
            {
                continue;
            }

            var stack = ProfileValueReader.TryGetInt(upd, "StackObjectsCount", "stackObjectsCount") ?? 1;
            if (stack < 1)
            {
                stack = 1;
            }

            if (map.TryGetValue(tpl, out var current))
            {
                map[tpl] = current + stack;
            }
            else
            {
                map[tpl] = stack;
            }
        }

        return map;
    }
}
