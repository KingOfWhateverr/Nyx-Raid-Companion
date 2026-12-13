using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace NyxRaidCompanion.Core.Indexing;

public static partial class ConditionFlattener
{
    private static string? TryGetString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            var extracted = ExtractScalarString(value);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return extracted;
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            var extracted = ExtractScalarString(value);
            if (!string.IsNullOrWhiteSpace(extracted))
            {
                return extracted;
            }
        }

        return null;
    }

    private static double? TryGetDouble(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var dv))
            {
                return dv;
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var dv))
            {
                return dv;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts a comma-delimited string for a property that may contain multiple values.
    ///
    /// This is used for keys like zoneIds/locationIds which are commonly encoded as arrays.
    /// </summary>
    private static string? TryGetStringList(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty(propertyName, out var value))
        {
            var list = ExtractScalarStringList(value);
            if (list.Count > 0)
            {
                return string.Join(",", list);
            }
        }

        // Allow pascal-case fallbacks for callers that pass camelCase.
        var alt = propertyName.Length > 0
            ? char.ToUpperInvariant(propertyName[0]) + propertyName[1..]
            : propertyName;

        if (obj.TryGetProperty(alt, out value))
        {
            var list = ExtractScalarStringList(value);
            if (list.Count > 0)
            {
                return string.Join(",", list);
            }
        }

        return null;
    }

    private static List<string> ExtractScalarStringList(JsonElement value)
    {
        var result = new List<string>();

        // Simple string -> single entry.
        if (value.ValueKind == JsonValueKind.String)
        {
            var s = value.GetString();
            if (!string.IsNullOrWhiteSpace(s))
            {
                result.Add(s);
            }
            return result;
        }

        // Array -> collect all scalar-ish entries.
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                // If someone embeds comma-delimited strings inside arrays, keep them as-is;
                // downstream normalization handles any later token splitting.
                var extracted = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    result.Add(extracted);
                }
            }
            return result;
        }

        // Wrapper object -> try common list/value/id keys.
        if (value.ValueKind == JsonValueKind.Object)
        {
            static bool TryGet(JsonElement obj, string key, out JsonElement v)
            {
                if (obj.TryGetProperty(key, out v))
                {
                    return true;
                }
                var alt = key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
                return obj.TryGetProperty(alt, out v);
            }

            if (TryGet(value, "list", out var v) ||
                TryGet(value, "items", out v) ||
                TryGet(value, "values", out v))
            {
                return ExtractScalarStringList(v);
            }

            if (TryGet(value, "value", out v) ||
                TryGet(value, "id", out v) ||
                TryGet(value, "_id", out v) ||
                TryGet(value, "name", out v))
            {
                var extracted = ExtractScalarString(v);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    result.Add(extracted);
                }
                return result;
            }
        }

        // Numbers or other: preserve as a single raw token if present.
        var fallback = ExtractScalarString(value);
        if (!string.IsNullOrWhiteSpace(fallback))
        {
            result.Add(fallback);
        }

        return result;
    }

    /// <summary>
    /// Best-effort scalar extraction for values that may be encoded as strings, arrays, or objects.
    /// </summary>
    private static string? ExtractScalarString(JsonElement value)
    {
        // Most common representation.
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        // Some values are numbers (rare but possible for counters); preserve the raw token.
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.GetRawText();
        }

        // Some condition schemas encode ids as a single-element array (e.g., location: ["bigmap"]).
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                var extracted = ExtractScalarString(item);
                if (!string.IsNullOrWhiteSpace(extracted))
                {
                    return extracted;
                }
            }

            return null;
        }

        // Some schemas use an object wrapper (e.g., location: { id: "bigmap" }).
        if (value.ValueKind == JsonValueKind.Object)
        {
            static string? TryGetFirst(JsonElement obj, params string[] keys)
            {
                foreach (var k in keys)
                {
                    if (obj.TryGetProperty(k, out var v))
                    {
                        var extracted = ExtractScalarString(v);
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            return extracted;
                        }
                    }

                    // Paschal-case fallbacks.
                    var alt = k.Length > 0 ? char.ToUpperInvariant(k[0]) + k[1..] : k;
                    if (obj.TryGetProperty(alt, out v))
                    {
                        var extracted = ExtractScalarString(v);
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            return extracted;
                        }
                    }
                }

                return null;
            }

            // Common wrapper keys seen in EFT/SPT data.
            //
            // Important fixed-schema cases:
            // - target: { Item: "locked_office" } (zone-ish keys)
            // - target: { List: ["bigmap"] } (map alias lists)
            //
            // ExtractScalarString already handles arrays, so trying "List" here will return the first
            // non-empty element.
            return TryGetFirst(value,
                "id", "_id",
                "item", "Item",
                "list", "List",
                "value", "key", "name",
                "locationId", "zoneId", "target");
        }

        return null;
    }

    private static int? TryGetInt(JsonElement node, string name)
    {
        if (!TryGet(node, name, out var v))
            return null;

        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
            return i;

        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out i))
            return i;

        return null;
    }

    private static bool? TryGetBool(JsonElement node, string name)
    {
        if (!TryGet(node, name, out var v))
            return null;

        if (v.ValueKind == JsonValueKind.True)
            return true;
        if (v.ValueKind == JsonValueKind.False)
            return false;

        if (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b))
            return b;

        return null;
    }
}
