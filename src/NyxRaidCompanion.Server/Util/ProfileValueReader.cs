using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace NyxRaidCompanion.Server.Util;

// SPT model versions can differ in property names and casing. Cache hits and misses
// for public instance properties only, without probing private state.
internal static class ProfileValueReader
{
    private static readonly ConcurrentDictionary<(Type Type, string PropertyName), PropertyLookup> PropertyCache = new();

    internal static object? GetObject(object? target, params string[] propertyNames)
    {
        if (target is null || propertyNames is null || propertyNames.Length == 0)
        {
            return null;
        }

        var type = target.GetType();
        foreach (var propertyName in propertyNames)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                continue;
            }

            var cacheKey = (type, propertyName);
            var property = PropertyCache.GetOrAdd(
                cacheKey,
                static key => new PropertyLookup(ResolveProperty(key.Type, key.PropertyName)))
                .Property;
            if (property is not null)
            {
                var value = property.GetValue(target);
                if (value is not null)
                {
                    return value;
                }
            }
        }

        return null;
    }

    private static PropertyInfo? ResolveProperty(Type type, string propertyName)
    {
        var exact = type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
        if (exact is not null)
        {
            return exact;
        }

        try
        {
            return type.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        }
        catch (AmbiguousMatchException)
        {
            foreach (var candidate in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (string.Equals(candidate.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }

            return null;
        }
    }

    internal static string? GetString(object? target, params string[] propertyNames)
        => GetObject(target, propertyNames)?.ToString();

    internal static int GetInt(object? target, params string[] propertyNames)
        => TryConvertInt(GetObject(target, propertyNames)) ?? 0;

    internal static int? TryGetInt(object? target, params string[] propertyNames)
        => TryConvertInt(GetObject(target, propertyNames));

    internal static long GetLong(object? target, params string[] propertyNames)
        => TryConvertLong(GetObject(target, propertyNames)) ?? 0L;

    internal static long? TryGetLong(object? target, params string[] propertyNames)
        => TryConvertLong(GetObject(target, propertyNames));

    internal static double GetDouble(object? target, params string[] propertyNames)
        => TryConvertDouble(GetObject(target, propertyNames)) ?? 0d;

    internal static double? TryGetDouble(object? target, params string[] propertyNames)
        => TryConvertDouble(GetObject(target, propertyNames));

    internal static bool GetBool(object? target, params string[] propertyNames)
        => TryConvertBool(GetObject(target, propertyNames)) ?? false;

    internal static bool? TryGetBool(object? target, params string[] propertyNames)
        => TryConvertBool(GetObject(target, propertyNames));

    internal static IEnumerable<(string Key, object? Value)> EnumerateKeyValuePairs(object? dictionaryLike)
    {
        if (dictionaryLike is not IEnumerable enumerable)
        {
            yield break;
        }

        foreach (var entry in enumerable)
        {
            if (entry is DictionaryEntry dictionaryEntry)
            {
                var key = dictionaryEntry.Key?.ToString();
                if (!string.IsNullOrWhiteSpace(key))
                {
                    yield return (key, dictionaryEntry.Value);
                }

                continue;
            }

            var itemKey = GetString(entry, "Key");
            if (!string.IsNullOrWhiteSpace(itemKey))
            {
                yield return (itemKey, GetObject(entry, "Value"));
            }
        }
    }

    internal static string? GetString(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetJsonProperty(element, propertyNames, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : value.ToString();
    }

    internal static int? GetInt(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetJsonProperty(element, propertyNames, out var value))
        {
            return null;
        }

        return TryConvertInt(value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString());
    }

    internal static bool? GetBool(JsonElement element, params string[] propertyNames)
    {
        if (!TryGetJsonProperty(element, propertyNames, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when value.TryGetInt32(out var number) => number != 0,
            JsonValueKind.String => TryConvertBool(value.GetString()),
            _ => null,
        };
    }

    private static bool TryGetJsonProperty(JsonElement element, string[] propertyNames, out JsonElement value)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object || propertyNames is null || propertyNames.Length == 0)
        {
            return false;
        }

        foreach (var propertyName in propertyNames)
        {
            if (!string.IsNullOrWhiteSpace(propertyName) && element.TryGetProperty(propertyName, out value))
            {
                return true;
            }
        }

        foreach (var propertyName in propertyNames)
        {
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                continue;
            }

            foreach (var candidate in element.EnumerateObject())
            {
                if (candidate.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = candidate.Value;
                    return true;
                }
            }
        }

        return false;
    }

    private static int? TryConvertInt(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            int i => i,
            long l => l is >= int.MinValue and <= int.MaxValue ? (int)l : null,
            short s => s,
            byte b => b,
            double d => (int)d,
            float f => (int)f,
            decimal m => (int)m,
            Enum e => Convert.ToInt32(e, CultureInfo.InvariantCulture),
            _ => int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null,
        };
    }

    private static long? TryConvertLong(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            double d => (long)d,
            float f => (long)f,
            decimal m => (long)m,
            Enum e => Convert.ToInt64(e, CultureInfo.InvariantCulture),
            _ => long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null,
        };
    }

    private static double? TryConvertDouble(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            decimal m => (double)m,
            _ => double.TryParse(value.ToString(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null,
        };
    }

    private static bool? TryConvertBool(object? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            bool b => b,
            int i => i != 0,
            long l => l != 0,
            _ => bool.TryParse(value.ToString(), out var parsed)
                ? parsed
                : null,
        };
    }

    private sealed record PropertyLookup(PropertyInfo? Property);
}
