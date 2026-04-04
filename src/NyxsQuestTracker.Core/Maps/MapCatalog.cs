using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Minimal catalog of Tarkov locations used for map id normalization and display-name lookup.
/// </summary>
/// <remarks>
/// This stays in Core and does not depend on SPT types. The server layer is responsible for building
/// the catalog from SPT location data.
///
/// Quest zone geometry and trigger ids are intentionally out of scope. Runtime quest zones come from
/// client scene objects such as <c>TriggerWithId</c> and need a separate source if we want zone-to-map
/// resolution.
/// </remarks>
/// <param name="MapsById">Map id to catalog entry.</param>
/// <param name="AliasToMapId">Alias text to map id lookup.</param>
public sealed record MapCatalog(
    IReadOnlyDictionary<string, MapCatalogEntry> MapsById,
    IReadOnlyDictionary<string, string> AliasToMapId
);

/// <summary>
/// One map entry within a <see cref="MapCatalog"/>.
/// </summary>
/// <param name="MapId">Concrete SPT location id.</param>
/// <param name="Name">Optional display name from the location database.</param>
public sealed record MapCatalogEntry(
    string MapId,
    string? Name
);
