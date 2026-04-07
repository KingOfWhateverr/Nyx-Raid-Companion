using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Holds the mutable in-session zone overlay captured from the client along with best-effort derived fallback data.
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogRuntimeState
{
    private readonly object _gate = new();

    private OverlayState _overlay = OverlayState.Empty;
    private DerivedState _derived = DerivedState.Empty;

    /// <summary>
    /// Returns the client-overlay candidate map ids for the supplied zone token.
    /// </summary>
    public IReadOnlyList<string> GetOverlayCandidates(string? zoneId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return Array.Empty<string>();
        }

        lock (_gate)
        {
            if (_overlay.ZoneToMap.TryGetValue(key, out var single))
            {
                return new[] { single };
            }

            if (_overlay.AmbiguousZones.Contains(key) && _overlay.MapToZones.Count > 0)
            {
                var candidates = _overlay.MapToZones
                    .Where(kv => kv.Value.Contains(key))
                    .Select(kv => kv.Key)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (candidates.Length > 0)
                {
                    return candidates;
                }
            }

            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Returns the derived-fallback candidate map ids for the supplied zone token.
    /// </summary>
    public IReadOnlyList<string> GetDerivedCandidates(string? zoneId)
    {
        var key = Normalize(zoneId);
        if (key is null)
        {
            return Array.Empty<string>();
        }

        lock (_gate)
        {
            if (_derived.ZoneToMap.TryGetValue(key, out var single))
            {
                return new[] { single };
            }

            if (_derived.AmbiguousZones.TryGetValue(key, out var candidates) && candidates.Count > 0)
            {
                return candidates;
            }

            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Gets a stable snapshot of the current client overlay.
    /// </summary>
    public QuestZoneCatalogSnapshotDto GetSnapshot()
    {
        lock (_gate)
        {
            return _overlay.Snapshot;
        }
    }

    /// <summary>
    /// Gets the last derived catalog snapshot, if any.
    /// </summary>
    public DerivedZoneCatalogSnapshotDto? GetDerivedSnapshot()
    {
        lock (_gate)
        {
            return _derived.Snapshot;
        }
    }

    /// <summary>
    /// Replaces the derived (locale-based) zone catalog.
    /// </summary>
    public void ReplaceDerived(DerivedZoneCatalogSnapshotDto snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var zoneToMap = new Dictionary<string, string>(snapshot.ZoneToMap, StringComparer.OrdinalIgnoreCase);
        var ambiguousZones = snapshot.AmbiguousZones.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<string>)kv.Value.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            _derived = new DerivedState(snapshot, zoneToMap, ambiguousZones);
        }
    }

    /// <summary>
    /// Replaces the current client overlay with a newly supplied payload.
    /// </summary>
    public QuestZoneCatalogApplyResult Apply(ClientZoneCatalogEnvelopeDto payload)
    {
        if (payload is null)
        {
            return QuestZoneCatalogApplyResult.Failure("missing_payload");
        }

        var blocks = NormalizePayload(payload);
        if (blocks.Count == 0)
        {
            return QuestZoneCatalogApplyResult.Failure("no_maps");
        }

        var nextZoneToMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nextAmbiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nextMapToZones = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var invalidEntries = new List<string>();

        foreach (var block in blocks)
        {
            var mapId = Normalize(block.MapId);
            if (mapId is null)
            {
                invalidEntries.Add("missing_mapId");
                continue;
            }

            if (!nextMapToZones.TryGetValue(mapId, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                nextMapToZones[mapId] = set;
            }

            var zones = block.Zones ?? Array.Empty<ClientZoneEntryDto>();
            foreach (var zone in zones)
            {
                var zoneId = Normalize(zone.ZoneId);
                if (zoneId is null)
                {
                    invalidEntries.Add($"{mapId}:missing_zoneId");
                    continue;
                }

                set.Add(zoneId);

                if (nextAmbiguous.Contains(zoneId))
                {
                    continue;
                }

                if (nextZoneToMap.TryGetValue(zoneId, out var existing))
                {
                    if (!existing.Equals(mapId, StringComparison.OrdinalIgnoreCase))
                    {
                        nextZoneToMap.Remove(zoneId);
                        nextAmbiguous.Add(zoneId);
                    }

                    continue;
                }

                nextZoneToMap[zoneId] = mapId;
            }
        }

        var snapshot = new QuestZoneCatalogSnapshotDto
        {
            ReceivedAtUtc = DateTime.UtcNow.ToString("O"),
            MapCount = nextMapToZones.Count,
            ZoneCount = nextZoneToMap.Count,
            AmbiguousZoneCount = nextAmbiguous.Count,
            AmbiguousZones = nextAmbiguous.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            ZoneToMap = new Dictionary<string, string>(nextZoneToMap, StringComparer.OrdinalIgnoreCase)
        };

        var overlay = new OverlayState(
            snapshot,
            new Dictionary<string, string>(nextZoneToMap, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(nextAmbiguous, StringComparer.OrdinalIgnoreCase),
            nextMapToZones.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlySet<string>)new HashSet<string>(kv.Value, StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase));

        lock (_gate)
        {
            _overlay = overlay;
        }

        return QuestZoneCatalogApplyResult.Success(snapshot, invalidEntries);
    }

    private static List<ClientZoneCatalogMapDto> NormalizePayload(ClientZoneCatalogEnvelopeDto payload)
    {
        if (payload.Maps is { Count: > 0 })
        {
            return payload.Maps
                .Where(m => m is not null)
                .Select(m => new ClientZoneCatalogMapDto { MapId = m!.MapId, Zones = m.Zones })
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(payload.MapId))
        {
            return new List<ClientZoneCatalogMapDto>
            {
                new()
                {
                    MapId = payload.MapId,
                    Zones = payload.Zones
                }
            };
        }

        return new List<ClientZoneCatalogMapDto>();
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private sealed record OverlayState(
        QuestZoneCatalogSnapshotDto Snapshot,
        IReadOnlyDictionary<string, string> ZoneToMap,
        IReadOnlySet<string> AmbiguousZones,
        IReadOnlyDictionary<string, IReadOnlySet<string>> MapToZones)
    {
        public static OverlayState Empty { get; } = new(
            new QuestZoneCatalogSnapshotDto(),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase));
    }

    private sealed record DerivedState(
        DerivedZoneCatalogSnapshotDto? Snapshot,
        IReadOnlyDictionary<string, string> ZoneToMap,
        IReadOnlyDictionary<string, IReadOnlyList<string>> AmbiguousZones)
    {
        public static DerivedState Empty { get; } = new(
            null,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
    }
}
