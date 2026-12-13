using System;
using System.Collections.Generic;
using System.Text.Json;

namespace NyxRaidCompanion.Server.Indexing;

internal static class QuestIndexJsonElementReader
{
    public static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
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

    public static string? TryGetStringIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    public static int? TryGetIntIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetInt32(out var i) ? i : (v.TryGetDouble(out var d) ? (int)Math.Round(d) : null),
            JsonValueKind.String => int.TryParse(v.GetString(), out var si) ? si : null,
            _ => null,
        };
    }

    public static double? TryGetDoubleIgnoreCase(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v))
        {
            return null;
        }

        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetDouble(out var d) ? d : null,
            JsonValueKind.String => double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sd) ? sd : null,
            _ => null,
        };
    }

    public static int? TryGetStackObjectsCount(JsonElement item)
    {
        if (!TryGetPropertyIgnoreCase(item, "upd", out var upd) || upd.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return TryGetIntIgnoreCase(upd, "StackObjectsCount") ?? TryGetIntIgnoreCase(upd, "stackObjectsCount");
    }

    public static IEnumerable<JsonElement> EnumerateRootRewardItems(JsonElement itemsArr)
    {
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
