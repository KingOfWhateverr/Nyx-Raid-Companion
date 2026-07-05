using System.Collections.Generic;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class AchievementDisplayNameResolver
{
    private static readonly string[] AchievementLocaleSuffixes =
    {
        "name",
        "Name",
        "shortName",
        "ShortName",
        "title",
        "Title",
        string.Empty,
    };

    private readonly SptLocaleCatalog _catalog;
    private readonly GlobalLocaleFallbackScanner _fallbackScanner;

    public AchievementDisplayNameResolver(SptLocaleCatalog catalog, GlobalLocaleFallbackScanner fallbackScanner)
    {
        _catalog = catalog;
        _fallbackScanner = fallbackScanner;
    }

    public string AchievementNameOrId(string achievementId)
    {
        if (string.IsNullOrWhiteSpace(achievementId))
        {
            return achievementId;
        }

        var id = achievementId.Trim();
        return ResolveAchievementNameFromLoadedLocale(id)
            ?? _fallbackScanner.FindFirstStringValue(id, AchievementLocaleSuffixes)
            ?? id;
    }

    private string? ResolveAchievementNameFromLoadedLocale(string id)
    {
        foreach (var suffix in AchievementLocaleSuffixes)
        {
            var key = string.IsNullOrWhiteSpace(suffix) ? id : $"{id} {suffix}";
            if (_catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}
