using System.Text.Json;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryLocalizationResolver(SptLocaleCatalog? catalog = null)
{
    public long LoadGeneration => catalog?.LoadGeneration ?? 0;
    public string Locale => catalog?.ActiveLocaleCode ?? "en";

    // Prefer the task’s own translations before consulting the global locale tables.
    internal string Text(string key, JsonElement source = default, string fallback = "")
    {
        var local = source.Field("localization");
        foreach (var code in new[] { Locale, "en" })
        {
            var value = local.Field(code).Str(key);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        if (catalog != null && (catalog.TryGetGlobalLocaleValue(key, out var text) || catalog.TryGetEnglishGlobalLocaleValue(key, out text)) && !string.IsNullOrWhiteSpace(text)) return text;
        return fallback;
    }
}
