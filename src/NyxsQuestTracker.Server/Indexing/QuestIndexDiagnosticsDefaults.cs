using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal static class QuestIndexDiagnosticsDefaults
{
    public static MapCatalogDiagnosticsDto BuildNoMapCatalogDiagnostics()
    {
        // Location DB map catalog provider has been removed in favor of a deterministic identity registry + locale.
        // Diagnostics keep the response shape stable for existing endpoints.
        return new MapCatalogDiagnosticsDto(
            CatalogAvailable: false,
            LocationsDirectory: null,
            MapCount: MapIdentityRegistry.CanonicalIdsInUiOrder.Count);
    }
}
