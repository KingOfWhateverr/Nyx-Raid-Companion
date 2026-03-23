using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Holds a client-supplied quest-zone catalog and provides deterministic resolution from zoneId to mapId.
/// <para>
/// Quest trigger zones are defined in client runtime scenes (Unity objects such as TriggerWithId).
/// The server does not have authoritative spatial data for these triggers.
/// </para>
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogService
{
    // Future hook for locale-derived zone synthesis.
    // Intentionally left uninitialized so default(false) avoids analyzer noise.
    private static readonly bool EnableDerivedLocaleZoneCatalog = false;

    private readonly ConcurrentDictionary<string, string> _zoneToMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _ambiguousZones = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _mapToZones = new(StringComparer.OrdinalIgnoreCase);

    private readonly QuestZoneCatalogFileService _fileCatalog;

    // Best-effort derived zone mapping from locales. Not authoritative.
    private readonly ConcurrentDictionary<string, string> _derivedZoneToMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _derivedAmbiguousZones = new(StringComparer.OrdinalIgnoreCase);

    private readonly ReaderWriterLockSlim _snapshotLock = new(LockRecursionPolicy.NoRecursion);
    private QuestZoneCatalogSnapshotDto _snapshot = new();
    private DerivedZoneCatalogSnapshotDto? _derivedSnapshot;

    /// <summary>Creates the zone catalog service.</summary>
    /// <param name="fileCatalog">Disk-backed catalog used as a fallback resolution source.</param>
    public QuestZoneCatalogService(QuestZoneCatalogFileService fileCatalog)
    {
        _fileCatalog = fileCatalog;
        _fileCatalog.LoadOrCreate();
    }

    /// <summary>
    /// Attempts to resolve a quest zone identifier to a map id.
    /// Returns <c>null</c> when unknown or ambiguous.
    /// </summary>
    public string? TryResolveMapId(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return null;
        }

        var key = zoneId.Trim();
        if (key.Length == 0)
        {
            return null;
        }

        // Prefer client-supplied mapping.
        if (_ambiguousZones.ContainsKey(key))
        {
            return null;
        }

        if (_zoneToMap.TryGetValue(key, out var mapId))
        {
            return mapId;
        }

        // Next: shipped/runtime file-backed catalog.
        var fileMapId = _fileCatalog.TryResolveMapId(key);
        if (!string.IsNullOrWhiteSpace(fileMapId))
        {
            return fileMapId;
        }

        // Fallback to derived mapping.
        if (!EnableDerivedLocaleZoneCatalog)
        {
            return null;
        }
        if (_derivedAmbiguousZones.ContainsKey(key))
        {
            return null;
        }

        return _derivedZoneToMap.TryGetValue(key, out mapId) ? mapId : null;
    }

    /// <summary>
    /// Attempts to resolve a quest zone identifier to all candidate map ids.
    /// <para>
    /// This is primarily used when the disk-backed catalog contains the same zone token under multiple maps.
    /// </para>
    /// </summary>
    public IReadOnlyList<string> TryResolveMapIds(string zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Array.Empty<string>();
        }

        var key = zoneId.Trim();
        if (key.Length == 0)
        {
            return Array.Empty<string>();
        }

        // If the client catalog already provides a deterministic single mapping, return it.
        if (!_ambiguousZones.ContainsKey(key) && _zoneToMap.TryGetValue(key, out var single))
        {
            return new[] { single };
        }

        // If the client catalog explicitly marked it ambiguous, return all client candidates.
        if (_ambiguousZones.ContainsKey(key))
        {
            var candidates = new List<string>();
            foreach (var kv in _mapToZones)
            {
                if (kv.Value.ContainsKey(key))
                {
                    candidates.Add(kv.Key);
                }
            }

            if (candidates.Count > 0)
            {
                candidates.Sort(StringComparer.OrdinalIgnoreCase);
                return candidates;
            }
        }

        // Fall back to shipped/runtime file-backed catalog.
        return _fileCatalog.TryResolveMapIds(key);
    }

    /// <summary>
    /// Attempts to resolve a quest zone identifier to a map id, using quest/condition provenance to break ties.
    /// Returns <c>null</c> when unknown or ambiguous.
    /// </summary>
    public string? TryResolveMapId(string zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return null;
        }

        var key = zoneId.Trim();
        if (key.Length == 0)
        {
            return null;
        }

        // Prefer client-supplied mapping when it is already deterministic.
        if (!_ambiguousZones.ContainsKey(key) && _zoneToMap.TryGetValue(key, out var mapId))
        {
            return mapId;
        }

        // Next: shipped/runtime file-backed catalog with provenance tie-break.
        var fileScopedMapId = _fileCatalog.TryResolveMapId(key, questId, conditionId);
        if (!string.IsNullOrWhiteSpace(fileScopedMapId))
        {
            return fileScopedMapId;
        }

        // Fall back to non-scoped lookup.
        return TryResolveMapId(key);
    }

    /// <summary>
    /// Attempts to resolve a quest zone identifier to all candidate map ids, using quest/condition provenance.
    /// </summary>
    public IReadOnlyList<string> TryResolveMapIds(string zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
        {
            return Array.Empty<string>();
        }

        var key = zoneId.Trim();
        if (key.Length == 0)
        {
            return Array.Empty<string>();
        }

        // If the client catalog already provides a deterministic single mapping, return it.
        if (!_ambiguousZones.ContainsKey(key) && _zoneToMap.TryGetValue(key, out var single))
        {
            return new[] { single };
        }

        // Prefer the file-backed provenance lookup for quest-item tie-breaks.
        var scoped = _fileCatalog.TryResolveMapIds(key, questId, conditionId);
        if (scoped.Count > 0)
        {
            return scoped;
        }

        // Fall back to non-scoped candidates.
        return TryResolveMapIds(key);
    }

    /// <summary>
    /// Gets a stable snapshot of the currently loaded catalog.
    /// </summary>
    public QuestZoneCatalogSnapshotDto GetSnapshot()
    {
        _snapshotLock.EnterReadLock();
        try
        {
            return _snapshot;
        }
        finally
        {
            _snapshotLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Gets the last derived catalog snapshot, if any.
    /// </summary>
    public DerivedZoneCatalogSnapshotDto? GetDerivedSnapshot()
    {
        _snapshotLock.EnterReadLock();
        try
        {
            return _derivedSnapshot;
        }
        finally
        {
            _snapshotLock.ExitReadLock();
        }
    }

    /// <summary>
    /// Replaces the derived (locale-based) zone catalog.
    /// </summary>
    public void ReplaceDerived(DerivedZoneCatalogSnapshotDto snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        _snapshotLock.EnterWriteLock();
        try
        {
            _derivedZoneToMap.Clear();
            foreach (var kv in snapshot.ZoneToMap)
            {
                _derivedZoneToMap[kv.Key] = kv.Value;
            }

            _derivedAmbiguousZones.Clear();
            foreach (var zone in snapshot.AmbiguousZones.Keys)
            {
                _derivedAmbiguousZones[zone] = 0;
            }

            _derivedSnapshot = snapshot;
        }
        finally
        {
            _snapshotLock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Replaces the currently loaded catalog with the provided payload.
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
            var mapId = (block.MapId ?? string.Empty).Trim();
            if (mapId.Length == 0)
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
            foreach (var z in zones)
            {
                var zoneId = (z.ZoneId ?? string.Empty).Trim();
                if (zoneId.Length == 0)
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

        // Publish state atomically.
        _snapshotLock.EnterWriteLock();
        try
        {
            _zoneToMap.Clear();
            foreach (var kv in nextZoneToMap)
            {
                _zoneToMap[kv.Key] = kv.Value;
            }

            _ambiguousZones.Clear();
            foreach (var zone in nextAmbiguous)
            {
                _ambiguousZones[zone] = 0;
            }

            _mapToZones.Clear();
            foreach (var kv in nextMapToZones)
            {
                var inner = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
                foreach (var zone in kv.Value)
                {
                    inner[zone] = 0;
                }
                _mapToZones[kv.Key] = inner;
            }

            _snapshot = snapshot;
        }
        finally
        {
            _snapshotLock.ExitWriteLock();
        }

        PersistLatest(snapshot);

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
                new ClientZoneCatalogMapDto
                {
                    MapId = payload.MapId,
                    Zones = payload.Zones
                }
            };
        }

        return new List<ClientZoneCatalogMapDto>();
    }

    private static void PersistLatest(QuestZoneCatalogSnapshotDto snapshot)
    {
        try
        {
            var dataDir = ModPathResolver.EnsureDataDirectory();
            var path = Path.Combine(dataDir, "client_zone_catalog_latest.json");
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort persistence. Failures should not prevent serving the UI.
        }
    }
}

/// <summary>Result of applying a client-supplied zone catalog payload.</summary>
/// <param name="Ok">True when the payload was accepted and a new snapshot was published.</param>
/// <param name="Error">Stable error code when <paramref name="Ok"/> is false.</param>
/// <param name="Snapshot">Published snapshot when successful.</param>
/// <param name="InvalidEntries">Non-fatal validation errors captured while parsing the payload.</param>
public sealed record QuestZoneCatalogApplyResult(
    bool Ok,
    string? Error,
    QuestZoneCatalogSnapshotDto? Snapshot,
    IReadOnlyList<string> InvalidEntries)
{
    /// <summary>Creates a successful apply result.</summary>
    /// <param name="snapshot">Published snapshot.</param>
    /// <param name="invalidEntries">Non-fatal validation errors captured while parsing the payload.</param>
    public static QuestZoneCatalogApplyResult Success(QuestZoneCatalogSnapshotDto snapshot, IReadOnlyList<string> invalidEntries)
        => new(true, null, snapshot, invalidEntries);

    /// <summary>Creates a failed apply result.</summary>
    /// <param name="error">Stable error code.</param>
    public static QuestZoneCatalogApplyResult Failure(string error)
        => new(false, error, null, Array.Empty<string>());
}
