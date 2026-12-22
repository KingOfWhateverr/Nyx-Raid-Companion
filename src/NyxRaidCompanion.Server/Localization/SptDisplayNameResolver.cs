using System.Collections.Generic;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptDisplayNameResolver
{
    private readonly SptLocaleCatalog _catalog;
    private readonly TaskLocaleTextResolver _taskLocale;
    private readonly ItemDisplayNameResolver _itemDisplayNames;
    private readonly TraderDisplayNameResolver _traderDisplayNames;
    private readonly CustomizationDisplayNameResolver _customizationDisplayNames;
    private readonly AchievementDisplayNameResolver _achievementDisplayNames;

    public SptDisplayNameResolver(
        SptLocaleCatalog catalog,
        TaskLocaleTextResolver taskLocale,
        ItemDisplayNameResolver itemDisplayNames,
        TraderDisplayNameResolver traderDisplayNames,
        CustomizationDisplayNameResolver customizationDisplayNames,
        AchievementDisplayNameResolver achievementDisplayNames)
    {
        _catalog = catalog;
        _taskLocale = taskLocale;
        _itemDisplayNames = itemDisplayNames;
        _traderDisplayNames = traderDisplayNames;
        _customizationDisplayNames = customizationDisplayNames;
        _achievementDisplayNames = achievementDisplayNames;
    }

    public string ActiveLocaleCode => _catalog.ActiveLocaleCode;

    public bool TryGetGlobalLocaleValue(string key, out string value)
        => _catalog.TryGetGlobalLocaleValue(key, out value);

    public bool TryGetEnglishGlobalLocaleValue(string key, out string value)
        => _catalog.TryGetEnglishGlobalLocaleValue(key, out value);

    public void RefreshLocaleSnapshot()
        => _catalog.Refresh();

    public string ItemShortNameOrTpl(string itemTpl)
        => _itemDisplayNames.ItemShortNameOrTpl(itemTpl);

    public string ItemNameOrTpl(string itemTpl)
        => _itemDisplayNames.ItemNameOrTpl(itemTpl);

    public IReadOnlyList<string> ItemNamesOrTpls(IReadOnlyList<string> itemTpls)
        => _itemDisplayNames.ItemNamesOrTpls(itemTpls);

    public bool IsTaskItemTpl(string? itemTpl)
        => _itemDisplayNames.IsTaskItemTpl(itemTpl);

    public bool IsSpecialItemTpl(string? itemTpl)
        => _itemDisplayNames.IsSpecialItemTpl(itemTpl);

    public string TraderNameOrId(string traderId)
        => _traderDisplayNames.TraderNameOrId(traderId);

    public string CustomizationNameOrId(string customizationId)
        => _customizationDisplayNames.CustomizationNameOrId(customizationId);

    public string AchievementNameOrId(string achievementId)
        => _achievementDisplayNames.AchievementNameOrId(achievementId);

    public string AchievementDescriptionOrEmpty(string achievementId)
        => _achievementDisplayNames.AchievementDescriptionOrEmpty(achievementId);

    public string TaskNameOrId(string taskId, string? nameOrLocaleKey)
        => _taskLocale.TaskNameOrId(taskId, nameOrLocaleKey);

    public string? TaskDescriptionOrNull(string taskId)
        => _taskLocale.TaskDescriptionOrNull(taskId);

    public string? ObjectiveTextOrNull(string taskId, string? conditionId)
        => _taskLocale.ObjectiveTextOrNull(taskId, conditionId);

    public (string? LocaleKey, string? Text) ResolveObjectiveLocaleBestEffort(string? conditionId)
        => _taskLocale.ResolveObjectiveLocaleBestEffort(conditionId);

    public (string? LocaleKey, string? Text) ResolveObjectiveLocale(string taskId, string? conditionId)
        => _taskLocale.ResolveObjectiveLocale(taskId, conditionId);
}
