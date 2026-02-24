using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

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

            var tpl = GetString(item, "_tpl") ?? GetString(item, "Tpl") ?? GetString(item, "tpl");
            if (string.IsNullOrWhiteSpace(tpl))
            {
                continue;
            }

            var upd = GetObject(item, "upd") ?? GetObject(item, "Upd") ?? GetObject(item, "upd".ToUpperInvariant());
            var spawned = GetBool(upd, "SpawnedInSession") ?? GetBool(upd, "spawnedInSession") ?? false;
            if (!spawned)
            {
                continue;
            }

            var stack = GetInt(upd, "StackObjectsCount") ?? GetInt(upd, "stackObjectsCount") ?? 1;
            if (stack < 1)
            {
                stack = 1;
            }

            if (map.TryGetValue(tpl, out var cur))
            {
                map[tpl] = cur + stack;
            }
            else
            {
                map[tpl] = stack;
            }
        }

        return map;
    }

    private static object? GetObject(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        return p?.GetValue(obj);
    }

    private static string? GetString(object obj, string propName)
    {
        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        return v?.ToString();
    }

    private static int? GetInt(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        if (v is null)
        {
            return null;
        }

        if (v is int i)
        {
            return i;
        }

        if (int.TryParse(v.ToString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static bool? GetBool(object? obj, string propName)
    {
        if (obj is null)
        {
            return null;
        }

        var t = obj.GetType();
        var p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        var v = p?.GetValue(obj);
        if (v is null)
        {
            return null;
        }

        if (v is bool b)
        {
            return b;
        }

        if (bool.TryParse(v.ToString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
