using System;
using System.Collections.Generic;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetStringIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static int? TryGetIntIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt32(out var i) ? i : (v.TryGetDouble(out var d) ? (int)Math.Round(d) : null),
            JsonValueKind.String => int.TryParse(v.GetString(), out var si) ? si : null,
            _ => null
        };
    }

    private static double? TryGetDoubleIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetDouble(out var d) ? d : null,
            JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : null,
            _ => null
        };
    }

    private static int? TryGetStackObjectsCount(JsonElement item)
    {
        if (!TryGetPropertyIgnoreCase(item, "upd", out var upd) || upd.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Common shape: upd.StackObjectsCount
        return TryGetIntIgnoreCase(upd, "StackObjectsCount") ?? TryGetIntIgnoreCase(upd, "stackObjectsCount");
    }

    private static IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
    {
        // Quest rewards encode items as a flattened tree; only emit roots to avoid double-counting child mods.
        foreach (var item in itemsArr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var hasParent = TryGetPropertyIgnoreCase(item, "parentId", out var parentIdEl)
                && parentIdEl.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(parentIdEl.GetString());

            if (!hasParent)
            {
                yield return item;
            }
        }
    }



}
