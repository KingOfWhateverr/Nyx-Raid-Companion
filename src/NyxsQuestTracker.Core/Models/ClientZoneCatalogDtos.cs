using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Client-supplied quest-zone catalog payload.
/// <para>
/// Quest trigger zones are runtime Unity objects on the client. The server location database does not
/// contain a canonical list of quest trigger identifiers or their world-space geometry.
/// </para>
/// <para>
/// The server accepts this payload so the indexer can deterministically resolve quest condition zone
/// identifiers (zoneId, zoneIds, target) to a map identifier.
/// </para>
/// </summary>
public sealed class ClientZoneCatalogEnvelopeDto
{
    /// <summary>
    /// Optional client identifier (useful for diagnostics when multiple clients are used).
    /// </summary>
    [JsonPropertyName("clientId")]
    public string? ClientId { get; init; }

    /// <summary>
    /// Optional client build/version string.
    /// </summary>
    [JsonPropertyName("clientVersion")]
    public string? ClientVersion { get; init; }

    /// <summary>
    /// Optional capture timestamp (UTC) in ISO 8601 form.
    /// </summary>
    [JsonPropertyName("capturedAtUtc")]
    public string? CapturedAtUtc { get; init; }

    /// <summary>
    /// Single-map upload: the EFT location id (example: bigmap).
    /// </summary>
    [JsonPropertyName("mapId")]
    public string? MapId { get; init; }

    /// <summary>
    /// Single-map upload: the zones captured for <see cref="MapId"/>.
    /// </summary>
    [JsonPropertyName("zones")]
    public IReadOnlyList<ClientZoneEntryDto>? Zones { get; init; }

    /// <summary>
    /// Multi-map upload: a set of per-map zone lists.
    /// </summary>
    [JsonPropertyName("maps")]
    public IReadOnlyList<ClientZoneCatalogMapDto>? Maps { get; init; }
}

/// <summary>
/// A per-map zone capture block.
/// </summary>
public sealed class ClientZoneCatalogMapDto
{
    /// <summary>Map identifier (EFT location id).</summary>
    /// <summary>
    /// EFT location id for this map block (example: bigmap).
    /// </summary>
    [JsonPropertyName("mapId")]
    public string? MapId { get; init; }

    /// <summary>Zones captured for <see cref="MapId"/>.</summary>
    /// <summary>
    /// Zones captured for <see cref="MapId"/>.
    /// </summary>
    [JsonPropertyName("zones")]
    public IReadOnlyList<ClientZoneEntryDto>? Zones { get; init; }
}

/// <summary>
/// A single quest trigger entry captured from the client runtime.
/// </summary>
public sealed class ClientZoneEntryDto
{
    /// <summary>
    /// The quest trigger identifier. This is expected to match quest condition zone identifiers.
    /// </summary>
    [JsonPropertyName("zoneId")]
    public string? ZoneId { get; init; }

    /// <summary>
    /// Optional trigger kind/type for diagnostics (example: PlaceItemTrigger).
    /// </summary>
    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    /// <summary>
    /// Trigger position in world coordinates.
    /// </summary>
    [JsonPropertyName("world")]
    public ClientWorldPosDto? World { get; init; }

    /// <summary>
    /// Optional bounds information when available.
    /// </summary>
    [JsonPropertyName("bounds")]
    public ClientWorldBoundsDto? Bounds { get; init; }
}

/// <summary>
/// World-space position.
/// </summary>
public sealed class ClientWorldPosDto
{
    /// <summary>X coordinate.</summary>
    /// <summary>X world coordinate.</summary>
    [JsonPropertyName("x")] public float X { get; init; }

    /// <summary>Y coordinate.</summary>
    /// <summary>Y world coordinate.</summary>
    [JsonPropertyName("y")] public float Y { get; init; }

    /// <summary>Z coordinate.</summary>
    /// <summary>Z world coordinate.</summary>
    [JsonPropertyName("z")] public float Z { get; init; }
}

/// <summary>
/// World-space axis-aligned bounds.
/// </summary>
public sealed class ClientWorldBoundsDto
{
    /// <summary>Bounds center position.</summary>
    /// <summary>Bounds center in world coordinates.</summary>
    [JsonPropertyName("center")] public ClientWorldPosDto? Center { get; init; }

    /// <summary>Bounds extents (half-size) along each axis.</summary>
    /// <summary>Bounds extents in world coordinates.</summary>
    [JsonPropertyName("extents")] public ClientWorldPosDto? Extents { get; init; }
}

/// <summary>
/// Server-side view of the currently loaded zone catalog.
/// </summary>
public sealed class QuestZoneCatalogSnapshotDto
{
    /// <summary>UTC timestamp when this snapshot was received/created (ISO 8601).</summary>
    /// <summary>When the snapshot was received by the server (UTC, ISO 8601).</summary>
    [JsonPropertyName("receivedAtUtc")]
    public string ReceivedAtUtc { get; init; } = DateTime.UtcNow.ToString("O");

    /// <summary>Number of maps present in the catalog.</summary>
    [JsonPropertyName("mapCount")]
    public int MapCount { get; init; }

    /// <summary>Number of resolved zone-to-map entries (excluding ambiguous zones).</summary>
    [JsonPropertyName("zoneCount")]
    public int ZoneCount { get; init; }

    /// <summary>Number of zones that were observed in multiple maps.</summary>
    [JsonPropertyName("ambiguousZoneCount")]
    public int AmbiguousZoneCount { get; init; }

    /// <summary>Sorted list of ambiguous zone ids.</summary>
    [JsonPropertyName("ambiguousZones")]
    public IReadOnlyList<string> AmbiguousZones { get; init; } = Array.Empty<string>();

    /// <summary>Resolved mapping from zone id to map id.</summary>
    [JsonPropertyName("zoneToMap")]
    public IReadOnlyDictionary<string, string> ZoneToMap { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
