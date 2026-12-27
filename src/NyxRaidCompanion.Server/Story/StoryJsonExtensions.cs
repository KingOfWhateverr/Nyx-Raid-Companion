using System.Text.Json;

namespace NyxRaidCompanion.Server.Story;

// SPT tables mix key casing and scalar/array targets. Missing fields read as undefined.
internal static class StoryJson
{

    internal static JsonElement Field(this JsonElement node, string key)
    {
        if (node.ValueKind != JsonValueKind.Object) return default;
        if (node.TryGetProperty(key, out var value)) return value;
        foreach (var property in node.EnumerateObject())
        {
            if (property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return property.Value;
        }
        return default;
    }

    internal static string Str(this JsonElement node, string key) =>
        node.Field(key).ToString();

    internal static string FirstTarget(this JsonElement node)
    {
        var target = node.Field("target");
        if (target.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in target.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    return item.ToString();
            return "";
        }
        return target.ValueKind == JsonValueKind.Object ? "" : target.ToString();
    }

    internal static double Number(this JsonElement node, string key, double fallback = 0) =>
        node.Field(key) is { ValueKind: JsonValueKind.Number } value ? value.GetDouble() : fallback;

    internal static bool Flag(this JsonElement node, string key) =>
        node.Field(key).ValueKind == JsonValueKind.True;

    internal static IEnumerable<JsonElement> Rows(this JsonElement node, string key) =>
        node.Field(key) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];

    internal static IEnumerable<JsonElement> Targets(this JsonElement node) =>
        node.Field("target").ValueKind == JsonValueKind.Array ? node.Rows("target") : [node.Field("target")];
}
