using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptDisplayNameResolver
{
    private readonly SptLocaleCatalog _catalog;
    private readonly QuestLocaleTextResolver _questLocale;
    private readonly ItemDisplayNameResolver _itemDisplayNames;
    private readonly TraderDisplayNameResolver _traderDisplayNames;
    private readonly CustomizationDisplayNameResolver _customizationDisplayNames;
    private readonly AchievementDisplayNameResolver _achievementDisplayNames;
    private readonly LocaleDiagnosticsService _diagnostics;

    public SptDisplayNameResolver(
        SptLocaleCatalog catalog,
        QuestLocaleTextResolver questLocale,
        ItemDisplayNameResolver itemDisplayNames,
        TraderDisplayNameResolver traderDisplayNames,
        CustomizationDisplayNameResolver customizationDisplayNames,
        AchievementDisplayNameResolver achievementDisplayNames,
        LocaleDiagnosticsService diagnostics)
    {
        _catalog = catalog;
        _questLocale = questLocale;
        _itemDisplayNames = itemDisplayNames;
        _traderDisplayNames = traderDisplayNames;
        _customizationDisplayNames = customizationDisplayNames;
        _achievementDisplayNames = achievementDisplayNames;
        _diagnostics = diagnostics;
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

    public bool IsQuestItemTpl(string? itemTpl)
        => _itemDisplayNames.IsQuestItemTpl(itemTpl);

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

    public string QuestNameOrId(string questId, string? nameOrLocaleKey)
        => _questLocale.QuestNameOrId(questId, nameOrLocaleKey);

    public string? ObjectiveTextOrNull(string questId, string? conditionId)
        => _questLocale.ObjectiveTextOrNull(questId, conditionId);

    public (string? LocaleKey, string? Text) ResolveObjectiveLocaleBestEffort(string? conditionId)
        => _questLocale.ResolveObjectiveLocaleBestEffort(conditionId);

    public (string? LocaleKey, string? Text) ResolveObjectiveLocale(string questId, string? conditionId)
        => _questLocale.ResolveObjectiveLocale(questId, conditionId);

    public (string? DbRoot, string? FilePath, int EntryCount) GetGlobalLocaleDiagnostics()
        => _diagnostics.GetGlobalLocaleDiagnostics();

    public IReadOnlyList<(string Key, bool Resolved, string? Value)> TraceObjectiveLocaleKeys(string? conditionId)
        => _diagnostics.TraceObjectiveLocaleKeys(conditionId);

    public IReadOnlyList<QuestLocaleEntryDto> DumpQuestLocales(string questId, IEnumerable<string>? conditionIds = null)
        => _diagnostics.DumpQuestLocales(questId, conditionIds);
}
