using NyxsQuestTracker.Core.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutLocaleResolver
{
    private readonly IGlobalLocaleCatalog _locale;

    public HideoutLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    public string GetAreaName(int type)
    {
        var key = $"hideout_area_{type}_name";
        return TryGetOrFallback(key, fallback: $"Area {type}");
    }

    public string GetStageDescription(int type, int level)
    {
        var key = $"hideout_area_{type}_stage_{level}_description";
        return TryGetOrFallback(key, fallback: string.Empty);
    }

    private string TryGetOrFallback(string key, string fallback)
    {
        // Some locale keys exist but resolve to blank strings. Treat those as missing.
        if (_locale.TryGet(key, out var v) && !string.IsNullOrWhiteSpace(v))
        {
            return v;
        }

        return fallback;
    }
}
