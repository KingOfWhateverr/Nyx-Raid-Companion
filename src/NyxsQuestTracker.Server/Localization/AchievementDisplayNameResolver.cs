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

    private static readonly string[] AchievementDescriptionLocaleSuffixes =
    {
        "description",
        "Description",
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
        return ResolveFromLoadedLocale(id, AchievementLocaleSuffixes)
            ?? _fallbackScanner.FindFirstStringValue(id, AchievementLocaleSuffixes)
            ?? id;
    }

    public string AchievementDescriptionOrEmpty(string achievementId)
    {
        if (string.IsNullOrWhiteSpace(achievementId))
        {
            return string.Empty;
        }

        var id = achievementId.Trim();
        return ResolveFromLoadedLocale(id, AchievementDescriptionLocaleSuffixes)
            ?? _fallbackScanner.FindFirstStringValue(id, AchievementDescriptionLocaleSuffixes)
            ?? string.Empty;
    }

    private string? ResolveFromLoadedLocale(string id, IReadOnlyList<string> suffixes)
    {
        foreach (var suffix in suffixes)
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
