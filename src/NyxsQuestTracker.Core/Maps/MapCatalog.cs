using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Minimal catalog of Tarkov locations used to normalize map identifiers and resolve display names.
/// <para>
/// This type is intentionally "plain" so it can live in the Core project (no SPT references).
/// The Server project is responsible for building this catalog from SPT's location database.
/// </para>
/// <para>
/// Important: this catalog intentionally does <b>not</b> contain quest zone geometry or quest trigger IDs.
/// Quest "zones" (place/visit/in-zone/flare areas) are backed by client runtime scene objects
/// (e.g., <c>TriggerWithId</c>) and must be supplied by a client-side exporter if we want deterministic
/// zone-to-map resolution.
/// </para>
/// </summary>
/// <param name="MapsById">Map ID -&gt; catalog entry.</param>
/// <param name="AliasToMapId">Alias text (usually a human name) -&gt; map ID lookup.</param>
public sealed record MapCatalog(
    IReadOnlyDictionary<string, MapCatalogEntry> MapsById,
    IReadOnlyDictionary<string, string> AliasToMapId
);

/// <summary>
/// One map entry within a <see cref="MapCatalog"/>.
/// </summary>
/// <param name="MapId">Concrete SPT location (map) ID.</param>
/// <param name="Name">Optional human-friendly name from the location DB.</param>
public sealed record MapCatalogEntry(
    string MapId,
    string? Name
);
