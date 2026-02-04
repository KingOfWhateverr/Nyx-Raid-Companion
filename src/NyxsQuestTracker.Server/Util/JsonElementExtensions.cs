using System;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Util;

internal static class JsonElementExtensions
{
    public static bool TryGetPropertyIgnoreCase(this JsonElement el, string name, out JsonElement value)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in el.EnumerateObject())
            {
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    public static string? TryGetStringIgnoreCase(this JsonElement el, string name)
    {
        if (!el.TryGetPropertyIgnoreCase(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }

    public static bool TryGetStringIgnoreCase(this JsonElement el, string name, out string? value)
    {
        value = el.TryGetStringIgnoreCase(name);
        return value is not null;
    }
}
