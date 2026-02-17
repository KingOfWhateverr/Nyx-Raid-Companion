using NyxsQuestTracker.Core.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Locale-backed hideout display-name resolver (current selected locale).
/// </summary>
[Injectable]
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
        if (_locale.TryGet(key, out var v) && !string.IsNullOrWhiteSpace(v))
        {
            return v;
        }

        return fallback;
    }
}
