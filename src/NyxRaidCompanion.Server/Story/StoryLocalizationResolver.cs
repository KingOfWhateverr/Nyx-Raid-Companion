using System.Text.Json;
using System.Text.RegularExpressions;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed partial class StoryLocalizationResolver(SptLocaleCatalog? catalog = null)
{
    [GeneratedRegex(@"\b(?:quests?|dossier|gated?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DisplayTerms();
    private static string Display(string value) => DisplayTerms().Replace(value, m => m.Value.ToUpperInvariant() switch
    {
        "QUEST" => "task",
        "QUESTS" => "tasks",
        "DOSSIER" => "file",
        "GATED" => "restricted",
        _ => "barrier"
    });

    public string Locale => catalog?.ActiveLocaleCode ?? "en";
    internal string Text(string key, JsonElement source = default, string fallback = "")
    {
        var local = source.Field("localization");
        foreach (var code in new[] { Locale, "en" })
        {
            var value = local.Field(code).Str(key);
            if (!string.IsNullOrWhiteSpace(value)) return Display(value);
        }
        if (catalog != null && (catalog.TryGetGlobalLocaleValue(key, out var text) || catalog.TryGetEnglishGlobalLocaleValue(key, out text)) && !string.IsNullOrWhiteSpace(text)) return Display(text);
        return fallback;
    }
}

internal static class StoryJson
{
    internal static JsonElement Field(this JsonElement node, string key)
    {
        if (node.ValueKind != JsonValueKind.Object) return default;
        if (node.TryGetProperty(key, out var value)) return value;
        foreach (var prop in node.EnumerateObject()) if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) return prop.Value;
        return default;
    }
    internal static string Str(this JsonElement node, string key) => node.Field(key).ToString();
    internal static double Number(this JsonElement node, string key, double fallback = 0) => node.Field(key) is { ValueKind: JsonValueKind.Number } value ? value.GetDouble() : fallback;
    internal static bool Flag(this JsonElement node, string key) => node.Field(key).ValueKind == JsonValueKind.True;
    internal static IEnumerable<JsonElement> Rows(this JsonElement node, string key) => node.Field(key) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
    internal static IEnumerable<JsonElement> Targets(this JsonElement node) => node.Field("target").ValueKind == JsonValueKind.Array ? node.Rows("target") : [node.Field("target")];
}
