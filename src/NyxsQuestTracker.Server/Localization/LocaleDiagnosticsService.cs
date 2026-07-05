using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class LocaleDiagnosticsService
{
    private readonly SptLocaleCatalog _catalog;
    private readonly QuestLocaleTextResolver _questLocale;

    public LocaleDiagnosticsService(SptLocaleCatalog catalog, QuestLocaleTextResolver questLocale)
    {
        _catalog = catalog;
        _questLocale = questLocale;
    }

    public (string? DbRoot, string? FilePath, int EntryCount) GetGlobalLocaleDiagnostics()
        => _catalog.GetGlobalLocaleDiagnostics();

    public IReadOnlyList<(string Key, bool Resolved, string? Value)> TraceObjectiveLocaleKeys(string? conditionId)
        => _questLocale.TraceObjectiveLocaleKeys(conditionId);

    public IReadOnlyList<QuestLocaleEntryDto> DumpQuestLocales(string questId, IEnumerable<string>? conditionIds = null)
        => _questLocale.DumpQuestLocales(questId, conditionIds);
}
