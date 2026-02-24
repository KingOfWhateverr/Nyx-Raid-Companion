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

    /// <summary>
    /// Creates a hideout locale resolver.
    /// </summary>
    /// <param name="locale">Locale catalog used for key lookups.</param>
    public HideoutLocaleResolver(IGlobalLocaleCatalog locale)
    {
        _locale = locale;
    }

    /// <summary>
    /// Gets a localized hideout area name.
    /// </summary>
    /// <param name="type">Hideout area type identifier.</param>
    public string GetAreaName(int type)
    {
        var key = $"hideout_area_{type}_name";
        return TryGetOrFallback(key, fallback: $"Area {type}");
    }

    /// <summary>
    /// Gets a localized stage description for a hideout area and level.
    /// </summary>
    /// <param name="type">Hideout area type identifier.</param>
    /// <param name="level">Hideout area stage level.</param>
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
