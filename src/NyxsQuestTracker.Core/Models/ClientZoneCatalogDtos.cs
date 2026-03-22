using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Client-supplied quest-zone catalog payload.
/// Unity trigger objects only exist on the client, so the server accepts this payload to map runtime
/// zone identifiers back to canonical EFT map ids.
/// </summary>
public sealed class ClientZoneCatalogEnvelopeDto
{
    [JsonPropertyName("clientId")]
    public string? ClientId { get; init; }

    [JsonPropertyName("clientVersion")]
    public string? ClientVersion { get; init; }

    [JsonPropertyName("capturedAtUtc")]
    public string? CapturedAtUtc { get; init; }

    // Single-map upload form.
    [JsonPropertyName("mapId")]
    public string? MapId { get; init; }

    [JsonPropertyName("zones")]
    public IReadOnlyList<ClientZoneEntryDto>? Zones { get; init; }

    // Multi-map upload form.
    [JsonPropertyName("maps")]
    public IReadOnlyList<ClientZoneCatalogMapDto>? Maps { get; init; }
}

/// <summary>
/// Per-map zone capture block.
/// </summary>
public sealed class ClientZoneCatalogMapDto
{
    [JsonPropertyName("mapId")]
    public string? MapId { get; init; }

    [JsonPropertyName("zones")]
    public IReadOnlyList<ClientZoneEntryDto>? Zones { get; init; }
}

/// <summary>
/// One quest trigger captured from the client runtime.
/// </summary>
public sealed class ClientZoneEntryDto
{
    [JsonPropertyName("zoneId")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("kind")]
    public string? Kind { get; init; }

    [JsonPropertyName("world")]
    public ClientWorldPosDto? World { get; init; }

    [JsonPropertyName("bounds")]
    public ClientWorldBoundsDto? Bounds { get; init; }
}

public sealed class ClientWorldPosDto
{
    [JsonPropertyName("x")]
    public float X { get; init; }

    [JsonPropertyName("y")]
    public float Y { get; init; }

    [JsonPropertyName("z")]
    public float Z { get; init; }
}

public sealed class ClientWorldBoundsDto
{
    [JsonPropertyName("center")]
    public ClientWorldPosDto? Center { get; init; }

    [JsonPropertyName("extents")]
    public ClientWorldPosDto? Extents { get; init; }
}

/// <summary>
/// Server-side snapshot of the currently loaded zone catalog.
/// </summary>
public sealed class QuestZoneCatalogSnapshotDto
{
    [JsonPropertyName("receivedAtUtc")]
    public string ReceivedAtUtc { get; init; } = DateTime.UtcNow.ToString("O");

    [JsonPropertyName("mapCount")]
    public int MapCount { get; init; }

    [JsonPropertyName("zoneCount")]
    public int ZoneCount { get; init; }

    [JsonPropertyName("ambiguousZoneCount")]
    public int AmbiguousZoneCount { get; init; }

    [JsonPropertyName("ambiguousZones")]
    public IReadOnlyList<string> AmbiguousZones { get; init; } = Array.Empty<string>();

    [JsonPropertyName("zoneToMap")]
    public IReadOnlyDictionary<string, string> ZoneToMap { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
