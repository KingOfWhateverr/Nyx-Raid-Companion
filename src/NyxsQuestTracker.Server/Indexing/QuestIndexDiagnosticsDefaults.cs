using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal static class QuestIndexDiagnosticsDefaults
{
    public static MapCatalogDiagnosticsDto BuildNoMapCatalogDiagnostics()
    {
        // The location DB map catalog provider is gone; map identity now comes from the registry + locale.
        // Keep the diagnostics shape the same for existing endpoints.
        return new MapCatalogDiagnosticsDto(
            CatalogAvailable: false,
            LocationsDirectory: null,
            MapCount: MapIdentityRegistry.CanonicalIdsInUiOrder.Count);
    }
}
