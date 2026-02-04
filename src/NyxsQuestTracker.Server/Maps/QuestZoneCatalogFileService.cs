using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Manages the disk-backed quest zone catalog (<c>data/quest-zones.json</c>).
/// <para>
/// The catalog is shipped as <c>Assets/quest-zones.master.json</c> and copied on first run only.
/// During index builds, newly discovered quest zones are appended into <c>unassignedZones</c>
/// deterministically (sorted). Map suggestions (when present) are best-effort and non-authoritative.
/// </para>
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogFileService
{
    private const string RuntimeFileName = "quest-zones.json";
    private const string MasterFileRelativePath = "Assets/quest-zones.master.json";


    private enum RuntimeFileProvisioning
    {
        Existing = 0,
        CopiedFromMaster = 1,
        CreatedEmpty = 2
    }


    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    /// <summary>Creates the disk-backed quest zone catalog service.</summary>
    /// <param name="logger">SPT logger.</param>
    public QuestZoneCatalogFileService(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    private QuestZoneCatalogFileDto _catalog = new();
    private byte[]? _lastPersistedHash;
    private DateTime _lastLoadedUtc;

    // Tracks newly-discovered zones observed since the last LoadOrCreate call.
    // This is used to emit a single informational line per index build.
    private int _newZonesSinceLoad;

    /// <summary>Gets a defensive copy of the current in-memory catalog.</summary>
    public QuestZoneCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return Clone(_catalog);
        }
    }

    /// <summary>
    /// Loads the runtime catalog (creating it from the shipped master file if missing).
    /// This method is safe to call multiple times.
    /// </summary>
    public void LoadOrCreate()
    {
        lock (_gate)
        {
            var provisioning = EnsureRuntimeFileExists();

            _catalog = LoadUnsafe();
            _lastLoadedUtc = DateTime.UtcNow;
            _lastPersistedHash = ComputeHash(SerializeDeterministic(_catalog));
            _newZonesSinceLoad = 0;

            // When provisioning a new runtime file, attempt deterministic self-curation:
            // if any unassigned zone has exactly one distinct suggested map across its occurrences,
            // promote it to that map and strip suggestions.
            if (provisioning != RuntimeFileProvisioning.Existing)
            {
                var promoted = PromoteSingleSuggestionZonesUnsafe();
                if (promoted)
                {
                    PersistUnsafe();
                }
            }
        }
    }

    /// <summary>
    /// Finalizes deterministic auto-assignments for zones that have exactly one distinct suggested map
    /// across all observed occurrences in <c>unassignedZones</c>.
    /// <para>
    /// This should be called <em>after</em> a full harvest pass so later occurrences can contribute
    /// additional suggestions before promotion.
    /// </para>
    /// </summary>
    public bool FinalizeSingleSuggestionAutoAssignments()
    {
        lock (_gate)
        {
            var promoted = PromoteSingleSuggestionZonesUnsafe();
            if (!promoted)
            {
                return false;
            }

            // Best-effort persistence: catalog remains correct in-memory even if write fails.
            return PersistUnsafe();
        }
    }

    /// <summary>
    /// Returns the count of newly discovered zones observed since the last <see cref="LoadOrCreate"/> call
    /// and resets the counter.
    /// </summary>
    public int ConsumeNewZoneAdditionsCount()
    {
        lock (_gate)
        {
            var n = _newZonesSinceLoad;
            _newZonesSinceLoad = 0;
            return n;
        }
    }

    /// <summary>Attempts to resolve a zone id to an assigned map id from the disk-backed catalog.</summary>
    /// <param name="zoneId">Zone identifier token.</param>
    /// <returns>Resolved map id, or <c>null</c> when unknown or ambiguous.</returns>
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

        lock (_gate)
        {
            string? foundMapId = null;

            foreach (var kv in _catalog.Maps)
            {
                var mapId = kv.Key;
                var zones = kv.Value?.Zones;
                if (zones is null)
                {
                    continue;
                }

                if (!zones.ContainsKey(key))
                {
                    continue;
                }

                if (foundMapId is null)
                {
                    foundMapId = mapId;
                    continue;
                }

                // Ambiguous: same zone appears under multiple maps.
                return null;
            }

            return foundMapId;
        }
    }

    /// <summary>
    /// Observes a discovered zone token produced by a specific objective/condition.
    /// Suggestions are only recorded for zones not already assigned under a map.
    /// </summary>
    public bool ObserveDiscoveredZone(
        string zoneId,
        string zoneType,
        string questId,
        string objectiveId,
        string? legacyObjectiveId = null,
        IReadOnlyCollection<string>? suggestedMaps = null)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(objectiveId))
        {
            return false;
        }

        var z = zoneId.Trim();
        if (z.Length == 0)
        {
            return false;
        }

        var q = questId.Trim();
        if (q.Length == 0)
        {
            return false;
        }

        var o = objectiveId.Trim();
        if (o.Length == 0)
        {
            return false;
        }

        var type = string.IsNullOrWhiteSpace(zoneType) ? "unknown" : zoneType.Trim();

        lock (_gate)
        {
            // If the zone is already assigned under a map, record the occurrence (optional provenance)
            // but DO NOT write suggestions.
            foreach (var map in _catalog.Maps.Values)
            {
                if (!map.Zones.TryGetValue(z, out var existing) || existing is null)
                {
                    continue;
                }

                var changed = MergeZone(existing, type, q, o, suggestedMaps: null);

                existing.Occurrences ??= new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
                if (ApplyLegacyMigrationAndCleanup(existing.Occurrences, q, o, legacyObjectiveId))
                {
                    changed = true;
                }

                return changed ? PersistUnsafe() : false;
            }

            // Unassigned zone bucket (keyed by zone id).
            if (!_catalog.UnassignedZones.TryGetValue(z, out var unassigned) || unassigned is null)
            {
                unassigned = new QuestZoneCatalogFileUnassignedZoneDto();
                _catalog.UnassignedZones[z] = unassigned;
            }

            var updated = MergeUnassigned(unassigned, type, q, o, suggestedMaps);

            unassigned.Occurrences ??= new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            var legacyChanged = ApplyLegacyMigrationAndCleanup(unassigned.Occurrences, q, o, legacyObjectiveId);
            if (!updated && !legacyChanged)
            {
                return false;
            }

            // Do not auto-promote here; promotion is a post-harvest step.
            return PersistUnsafe();
        }
    }

    /// <summary>
    /// Ensures the catalog contains empty map buckets for every canonical EFT location id.
    /// Structural only (no guessing) and makes manual curation easier.
    /// </summary>
    public bool EnsureMapBuckets(IEnumerable<string> canonicalMapIds)
    {
        if (canonicalMapIds is null)
        {
            return false;
        }

        lock (_gate)
        {
            var changed = false;

            foreach (var id in canonicalMapIds)
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                var key = id.Trim();
                if (key.Length == 0)
                {
                    continue;
                }

                if (!_catalog.Maps.ContainsKey(key))
                {
                    _catalog.Maps[key] = new QuestZoneCatalogFileMapDto { Zones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase) };
                    changed = true;
                }
            }

            return changed ? PersistUnsafe() : false;
        }
    }

    /// <summary>Derives a stable zone type hint from a quest condition type.</summary>
    /// <param name="conditionType">Condition type string from the raw quest payload.</param>
    /// <returns>Zone type hint (e.g., item, visit, zone, exit) or <c>unknown</c>.</returns>
    public static string DeriveZoneTypeFromConditionType(string? conditionType)
    {
        var t = (conditionType ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return "unknown";
        }

        return t switch
        {
            "PlaceBeacon" or "LeaveItemAtLocation" or "PlaceItem" => "item",
            "VisitPlace" => "visit",
            "InZone" or "ConditionZone" or "ConditionInZone" => "zone",
            "LaunchFlare" => "flare",
            "ExitName" or "ExitStatus" => "exit",
            _ => "unknown"
        };
    }

    
private static bool IsMongoObjectId(string? s)
{
    if (string.IsNullOrWhiteSpace(s) || s!.Length != 24)
    {
        return false;
    }

    for (var i = 0; i < s.Length; i++)
    {
        var c = s[i];
        var isHex =
            (c >= '0' && c <= '9') ||
            (c >= 'a' && c <= 'f') ||
            (c >= 'A' && c <= 'F');
        if (!isHex)
        {
            return false;
        }
    }

    return true;
}

private static (string QuestId, string ConditionId)? TrySplitObjectiveId(string objectiveId)
{
    if (string.IsNullOrWhiteSpace(objectiveId))
    {
        return null;
    }

    var idx = objectiveId.IndexOf(':');
    if (idx <= 0 || idx >= objectiveId.Length - 1)
    {
        return null;
    }

    var q = objectiveId.Substring(0, idx);
    var c = objectiveId.Substring(idx + 1);
    if (string.IsNullOrWhiteSpace(q) || string.IsNullOrWhiteSpace(c))
    {
        return null;
    }

    return (q, c);
}
private static bool ApplyLegacyMigrationAndCleanup(
    IDictionary<string, QuestZoneCatalogFileOccurrenceDto> occurrences,
    string questId,
    string canonicalObjectiveId,
    string? legacyObjectiveId)
{
    if (occurrences is null)
    {
        return false;
    }

    var changed = false;
    changed |= MigrateLegacyObjectiveId(occurrences, questId, canonicalObjectiveId, legacyObjectiveId);
    changed |= CleanupLegacyGuidObjectiveIds(occurrences, questId);
    return changed;
}


private static bool MigrateLegacyObjectiveId(
    IDictionary<string, QuestZoneCatalogFileOccurrenceDto> occurrences,
    string questId,
    string canonicalObjectiveId,
    string? legacyObjectiveId)
{
    if (occurrences.Count == 0 || string.IsNullOrWhiteSpace(legacyObjectiveId))
    {
        return false;
    }

    var legacy = legacyObjectiveId!.Trim();
    if (legacy.Length == 0 || !occurrences.TryGetValue(legacy, out var legacyOcc))
    {
        return false;
    }

    // If canonical doesn't exist, move legacy -> canonical.
    if (!occurrences.TryGetValue(canonicalObjectiveId, out var canonicalOcc))
    {
        occurrences.Remove(legacy);

        legacyOcc.ObjectiveId = canonicalObjectiveId;
        legacyOcc.QuestId = questId;

        occurrences[canonicalObjectiveId] = legacyOcc;
        return true;
    }

    // Canonical exists: merge minimal fields and drop legacy.
    var changed = false;

    if (canonicalOcc.SuggestedMaps is null && legacyOcc.SuggestedMaps is not null)
    {
        canonicalOcc.SuggestedMaps = legacyOcc.SuggestedMaps;
        changed = true;
    }
    else if (canonicalOcc.SuggestedMaps is not null && legacyOcc.SuggestedMaps is not null)
    {
        var set = new HashSet<string>(canonicalOcc.SuggestedMaps, StringComparer.OrdinalIgnoreCase);
        var before = set.Count;
        foreach (var m in legacyOcc.SuggestedMaps)
        {
            set.Add(m);
        }

        if (set.Count != before)
        {
            canonicalOcc.SuggestedMaps = set.ToList();
            changed = true;
        }
    }

    occurrences.Remove(legacy);
    // Legacy key removed (and canonical already exists). Regardless of whether we merged any metadata,
    // the catalog changed by dropping the legacy objective id.
    return true;
}

private static bool CleanupLegacyGuidObjectiveIds(
    IDictionary<string, QuestZoneCatalogFileOccurrenceDto> occurrences,
    string questId)
{
    if (occurrences.Count == 0)
    {
        return false;
    }

    // Only clean GUID-suffixed keys if we see at least one canonical mongo/objectid key for the same quest.
    var hasMongo = false;
    foreach (var key in occurrences.Keys)
    {
        var split = TrySplitObjectiveId(key);
        if (split is null)
        {
            continue;
        }

        if (!string.Equals(split.Value.QuestId, questId, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (IsMongoObjectId(split.Value.ConditionId))
        {
            hasMongo = true;
            break;
        }
    }

    if (!hasMongo)
    {
        return false;
    }

    var removedAny = false;
    var toRemove = new List<string>();
    foreach (var key in occurrences.Keys)
    {
        var split = TrySplitObjectiveId(key);
        if (split is null)
        {
            continue;
        }

        if (!string.Equals(split.Value.QuestId, questId, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (Guid.TryParse(split.Value.ConditionId, out _))
        {
            toRemove.Add(key);
        }
    }

    foreach (var k in toRemove)
    {
        occurrences.Remove(k);
        removedAny = true;
    }

    return removedAny;
}

private static bool MergeZone(
        QuestZoneCatalogFileZoneDto zone,
        string zoneType,
        string questId,
        string objectiveId,
        IReadOnlyCollection<string>? suggestedMaps)
    {
        var changed = false;

        // Only update type when the existing type is unknown.
        if (string.IsNullOrWhiteSpace(zone.Type) || zone.Type.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(zoneType) && !zoneType.Equals("unknown", StringComparison.OrdinalIgnoreCase))
            {
                zone.Type = zoneType;
                changed = true;
            }
        }

        // Occurrences are optional provenance.
        zone.Occurrences ??= new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
        if (!zone.Occurrences.TryGetValue(objectiveId, out var occ))
        {
            occ = new QuestZoneCatalogFileOccurrenceDto { QuestId = questId, ObjectiveId = objectiveId };
            zone.Occurrences[objectiveId] = occ;
            changed = true;
        }
        else
        {
            // Keep quest id consistent if it was empty/legacy.
            if (string.IsNullOrWhiteSpace(occ.QuestId))
            {
                occ.QuestId = questId;
                changed = true;
            }
        }

        // Suggestions are not recorded for assigned zones by design.
        if (occ.SuggestedMaps is not null)
        {
            occ.SuggestedMaps = null;
            changed = true;
        }

        return changed;
    }

    private static bool MergeUnassigned(
        QuestZoneCatalogFileUnassignedZoneDto unassigned,
        string zoneType,
        string questId,
        string objectiveId,
        IReadOnlyCollection<string>? suggestedMaps)
    {
        var changed = false;

        // Only update type when the existing type is unknown.
        if (string.IsNullOrWhiteSpace(unassigned.Type) || unassigned.Type.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(zoneType) && !zoneType.Equals("unknown", StringComparison.OrdinalIgnoreCase))
            {
                unassigned.Type = zoneType;
                changed = true;
            }
        }

        if (!unassigned.Occurrences.TryGetValue(objectiveId, out var occ))
        {
            occ = new QuestZoneCatalogFileOccurrenceDto { QuestId = questId, ObjectiveId = objectiveId };
            unassigned.Occurrences[objectiveId] = occ;
            changed = true;
        }
        else
        {
            if (!string.Equals(occ.QuestId, questId, StringComparison.OrdinalIgnoreCase))
            {
                // Objective ids are stable (<QuestId>:<ConditionId>), so mismatches indicate legacy data.
                // Keep the first-seen quest id unless it was empty.
                if (string.IsNullOrWhiteSpace(occ.QuestId))
                {
                    occ.QuestId = questId;
                    changed = true;
                }
            }
        }

        var normalized = NormalizeSuggestedMaps(suggestedMaps);
        if (normalized is null)
        {
            if (occ.SuggestedMaps is not null)
            {
                occ.SuggestedMaps = null;
                changed = true;
            }

            return changed;
        }

        if (occ.SuggestedMaps is null)
        {
            occ.SuggestedMaps = normalized;
            changed = true;
            return changed;
        }

        // Union.
        var set = new HashSet<string>(occ.SuggestedMaps, StringComparer.OrdinalIgnoreCase);
        var before = set.Count;
        foreach (var m in normalized)
        {
            set.Add(m);
        }

        if (set.Count != before)
        {
            occ.SuggestedMaps = set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            changed = true;
        }

        return changed;
    }

    private static List<string>? NormalizeSuggestedMaps(IReadOnlyCollection<string>? suggestedMaps)
    {
        if (suggestedMaps is null || suggestedMaps.Count == 0)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in suggestedMaps)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var id = raw.Trim();
            if (id.Length == 0)
            {
                continue;
            }

            set.Add(id);
        }

        if (set.Count == 0)
        {
            return null;
        }

        return set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private RuntimeFileProvisioning EnsureRuntimeFileExists()
    {
        var dataDir = ModPathResolver.EnsureDataDirectory();
        var runtimePath = Path.Combine(dataDir, RuntimeFileName);
        if (File.Exists(runtimePath))
        {
            return RuntimeFileProvisioning.Existing;
        }

        var assemblyDir = ModPathResolver.GetAssemblyDirectory();
        var masterPath = Path.Combine(assemblyDir, MasterFileRelativePath);

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: null,
            createEmpty: p =>
            {
                _logger.Error(
                    $"[Nyx''s Quest Tracker] Quest zone catalog missing. " +
                    $"Runtime file not found at '{runtimePath}' and master file not found at '{masterPath}'. " +
                    $"Creating an empty catalog as a last resort; zone suggestions will be unavailable until curated.");

                var empty = new QuestZoneCatalogFileDto
                {
                    Version = 3,
                    Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase),
                    UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
                };

                File.WriteAllText(p, SerializeDeterministic(empty), Encoding.UTF8);
            });

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            return RuntimeFileProvisioning.CopiedFromMaster;
        }

        if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            return RuntimeFileProvisioning.CreatedEmpty;
        }

        return RuntimeFileProvisioning.Existing;
    }

    private bool PromoteSingleSuggestionZonesUnsafe()
    {
        // Determine zones whose distinct suggested maps (across all occurrences) collapse to exactly one value.
        // If so, promote to that map and remove suggestions to keep the runtime file authoritative and clean.
        if (_catalog.UnassignedZones.Count == 0)
        {
            return false;
        }

        var promotions = new List<(string ZoneId, string MapId)>();

        foreach (var zoneKv in _catalog.UnassignedZones)
        {
            var zoneId = zoneKv.Key;
            var unassigned = zoneKv.Value;

            if (unassigned?.Occurrences is null || unassigned.Occurrences.Count == 0)
            {
                continue;
            }

            var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var occ in unassigned.Occurrences.Values)
            {
                if (occ?.SuggestedMaps is null || occ.SuggestedMaps.Count == 0)
                {
                    continue;
                }

                foreach (var m in occ.SuggestedMaps)
                {
                    if (string.IsNullOrWhiteSpace(m))
                    {
                        continue;
                    }

                    distinct.Add(m.Trim());
                    if (distinct.Count > 1)
                    {
                        break;
                    }
                }

                if (distinct.Count > 1)
                {
                    break;
                }
            }

            if (distinct.Count == 1)
            {
                var mapId = distinct.First();
                if (!string.IsNullOrWhiteSpace(mapId))
                {
                    promotions.Add((zoneId, mapId));
                }
            }
        }

        if (promotions.Count == 0)
        {
            return false;
        }

        foreach (var (zoneId, mapId) in promotions)
        {
            if (!_catalog.UnassignedZones.TryGetValue(zoneId, out var unassigned) || unassigned is null)
            {
                continue;
            }

            if (!_catalog.Maps.TryGetValue(mapId, out var mapDto) || mapDto is null)
            {
                mapDto = new QuestZoneCatalogFileMapDto();
                _catalog.Maps[mapId] = mapDto;
            }

            if (!mapDto.Zones.TryGetValue(zoneId, out var zoneDto) || zoneDto is null)
            {
                zoneDto = new QuestZoneCatalogFileZoneDto
                {
                    Type = string.IsNullOrWhiteSpace(unassigned.Type) ? "unknown" : unassigned.Type.Trim()
                };
            }

            // Move occurrences and strip suggestions entirely.
            if (unassigned.Occurrences is not null && unassigned.Occurrences.Count > 0)
            {
                foreach (var occKv in unassigned.Occurrences)
                {
                    if (occKv.Value is not null)
                    {
                        occKv.Value.SuggestedMaps = null;
                    }
                }

                zoneDto.Occurrences = unassigned.Occurrences;
            }

            mapDto.Zones[zoneId] = zoneDto;

            _catalog.UnassignedZones.Remove(zoneId);
        }

        return true;
    }

    private QuestZoneCatalogFileDto LoadUnsafe()
    {
        var dataDir = ModPathResolver.EnsureDataDirectory();
        var path = Path.Combine(dataDir, RuntimeFileName);

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);

            // Attempt v3+ first.
            var dto = JsonSerializer.Deserialize<QuestZoneCatalogFileDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (dto is not null && dto.Version >= 3)
            {
                return dto;
            }

            // Attempt legacy v1/v2.
            var legacy = JsonSerializer.Deserialize<LegacyQuestZoneCatalogFileDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (legacy is not null)
            {
                return ConvertLegacyToV3(legacy);
            }

            return new QuestZoneCatalogFileDto();
        }
        catch
        {
            return new QuestZoneCatalogFileDto();
        }
    }

    private bool PersistUnsafe()
    {
        var json = SerializeDeterministic(_catalog);
        var hash = ComputeHash(json);

        if (_lastPersistedHash is not null && hash.SequenceEqual(_lastPersistedHash))
        {
            return false;
        }

        var dataDir = ModPathResolver.EnsureDataDirectory();
        var path = Path.Combine(dataDir, RuntimeFileName);
        var tmp = path + ".tmp";

        // Best-effort persistence: external processes (AV scanners, text editors, etc.) may
        // temporarily lock the file. Persist failures must never abort index builds.
        //
        // Determinism note: retries use fixed counts and fixed delays.
        File.WriteAllText(tmp, json, Encoding.UTF8);

        var attempts = 3;
        for (var i = 0; i < attempts; i++)
        {
            try
            {
                // File.Replace requires the destination to exist. We ensured it exists on load.
                if (File.Exists(path))
                {
                    File.Replace(tmp, path, destinationBackupFileName: null);
                }
                else
                {
                    File.Move(tmp, path);
                }

                _lastPersistedHash = hash;
                return true;
            }
            catch (IOException ex)
            {
                // Retry, then fall back to a non-atomic overwrite on the last attempt.
                if (i < attempts - 1)
                {
                    Thread.Sleep(25);
                    continue;
                }

                try
                {
                    File.Copy(tmp, path, overwrite: true);
                    File.Delete(tmp);
                    _lastPersistedHash = hash;
                    _logger.Warning($"[Nyx''s Quest Tracker] Failed to atomically persist '{RuntimeFileName}' (file locked); used overwrite fallback. {ex.Message}");
                    return true;
                }
                catch (Exception ex2)
                {
                    _logger.Warning($"[Nyx''s Quest Tracker] Failed to persist '{RuntimeFileName}' (file locked); continuing without saving. {ex2.Message}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.Warning($"[Nyx''s Quest Tracker] Failed to persist '{RuntimeFileName}'; continuing without saving. {ex.Message}");
                return false;
            }
        }

        return false;
    }

    private static string SerializeDeterministic(QuestZoneCatalogFileDto dto)
    {
        var ordered = new QuestZoneCatalogFileDto
        {
            Version = dto.Version,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase),
            UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var mapId in dto.Maps.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var map = dto.Maps[mapId] ?? new QuestZoneCatalogFileMapDto();
            var orderedMap = new QuestZoneCatalogFileMapDto
            {
                Zones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase)
            };

            foreach (var zoneId in map.Zones.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var zone = map.Zones[zoneId] ?? new QuestZoneCatalogFileZoneDto();

                var orderedZone = new QuestZoneCatalogFileZoneDto
                {
                    Type = string.IsNullOrWhiteSpace(zone.Type) ? "unknown" : zone.Type,
                    Occurrences = OrderOccurrences(zone.Occurrences, includeSuggestions: false)
                };

                if (orderedZone.Occurrences is not null && orderedZone.Occurrences.Count == 0)
                {
                    orderedZone.Occurrences = null;
                }

                orderedMap.Zones[zoneId] = orderedZone;
            }

            ordered.Maps[mapId] = orderedMap;
        }

        foreach (var zoneId in dto.UnassignedZones.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var un = dto.UnassignedZones[zoneId] ?? new QuestZoneCatalogFileUnassignedZoneDto();

            var orderedUn = new QuestZoneCatalogFileUnassignedZoneDto
            {
                Type = string.IsNullOrWhiteSpace(un.Type) ? "unknown" : un.Type,
                Occurrences = OrderOccurrences(un.Occurrences, includeSuggestions: true) ?? new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase)
            };

            ordered.UnassignedZones[zoneId] = orderedUn;
        }

        return JsonSerializer.Serialize(ordered, s_json);
    }

    private static Dictionary<string, QuestZoneCatalogFileOccurrenceDto>? OrderOccurrences(
        IDictionary<string, QuestZoneCatalogFileOccurrenceDto>? occurrences,
        bool includeSuggestions)
    {
        if (occurrences is null || occurrences.Count == 0)
        {
            return null;
        }

        var ordered = new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in occurrences.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var src = occurrences[key] ?? new QuestZoneCatalogFileOccurrenceDto();

            var dst = new QuestZoneCatalogFileOccurrenceDto
            {
                QuestId = src.QuestId ?? string.Empty,
                ObjectiveId = src.ObjectiveId ?? string.Empty,
                SuggestedMaps = includeSuggestions ? NormalizeSuggestedMaps(src.SuggestedMaps) : null
            };

            if (dst.SuggestedMaps is not null && dst.SuggestedMaps.Count == 0)
            {
                dst.SuggestedMaps = null;
            }

            ordered[key] = dst;
        }

        return ordered;
    }

    private static byte[] ComputeHash(string text)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }

    private static QuestZoneCatalogFileDto Clone(QuestZoneCatalogFileDto src)
    {
        var dst = new QuestZoneCatalogFileDto
        {
            Version = src.Version,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase),
            UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var mapKv in src.Maps)
        {
            var map = mapKv.Value ?? new QuestZoneCatalogFileMapDto();
            var mapDto = new QuestZoneCatalogFileMapDto
            {
                Zones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase)
            };

            foreach (var zoneKv in map.Zones)
            {
                var z = zoneKv.Value ?? new QuestZoneCatalogFileZoneDto();
                mapDto.Zones[zoneKv.Key] = new QuestZoneCatalogFileZoneDto
                {
                    Type = z.Type ?? "unknown",
                    Occurrences = z.Occurrences is null ? null : new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(z.Occurrences, StringComparer.OrdinalIgnoreCase)
                };
            }

            dst.Maps[mapKv.Key] = mapDto;
        }

        foreach (var zoneKv in src.UnassignedZones)
        {
            var un = zoneKv.Value ?? new QuestZoneCatalogFileUnassignedZoneDto();
            dst.UnassignedZones[zoneKv.Key] = new QuestZoneCatalogFileUnassignedZoneDto
            {
                Type = un.Type ?? "unknown",
                Occurrences = un.Occurrences is null
                    ? new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(un.Occurrences, StringComparer.OrdinalIgnoreCase)
            };
        }

        return dst;
    }

    // Legacy conversion
    private sealed class LegacyQuestZoneCatalogFileDto
    {
        public int Version { get; set; } = 1;
        public Dictionary<string, LegacyMapDto> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, LegacyEntryDto> UnassignedZones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class LegacyMapDto
    {
        public Dictionary<string, LegacyEntryDto> Zones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class LegacyEntryDto
    {
        public string Type { get; set; } = "unknown";
        public List<string> Quests { get; set; } = new();
        public LegacySuggestionsDto? Suggestions { get; set; }
    }

    private sealed class LegacySuggestionsDto
    {
        public Dictionary<string, object> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static QuestZoneCatalogFileDto ConvertLegacyToV3(LegacyQuestZoneCatalogFileDto legacy)
    {
        var v3 = new QuestZoneCatalogFileDto
        {
            Version = 3,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase),
            UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var mapKv in legacy.Maps)
        {
            var mapDto = new QuestZoneCatalogFileMapDto
            {
                Zones = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase)
            };

            foreach (var zoneKv in (mapKv.Value?.Zones ?? new Dictionary<string, LegacyEntryDto>(StringComparer.OrdinalIgnoreCase)))
            {
                var legacyEntry = zoneKv.Value ?? new LegacyEntryDto();
                var zoneDto = new QuestZoneCatalogFileZoneDto
                {
                    Type = legacyEntry.Type ?? "unknown",
                    Occurrences = new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase)
                };

                foreach (var q in (legacyEntry.Quests ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var key = $"legacy:{q}";
                    zoneDto.Occurrences[key] = new QuestZoneCatalogFileOccurrenceDto
                    {
                        QuestId = q,
                        ObjectiveId = key,
                        SuggestedMaps = null
                    };
                }

                if (zoneDto.Occurrences.Count == 0)
                {
                    zoneDto.Occurrences = null;
                }

                mapDto.Zones[zoneKv.Key] = zoneDto;
            }

            v3.Maps[mapKv.Key] = mapDto;
        }

        foreach (var zoneKv in legacy.UnassignedZones)
        {
            var legacyEntry = zoneKv.Value ?? new LegacyEntryDto();
            var un = new QuestZoneCatalogFileUnassignedZoneDto
            {
                Type = legacyEntry.Type ?? "unknown",
                Occurrences = new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase)
            };

            var legacySuggestedMaps = (legacyEntry.Suggestions?.Maps?.Keys ?? Enumerable.Empty<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var q in (legacyEntry.Quests ?? new List<string>()).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var key = $"legacy:{q}";
                un.Occurrences[key] = new QuestZoneCatalogFileOccurrenceDto
                {
                    QuestId = q,
                    ObjectiveId = key,
                    SuggestedMaps = legacySuggestedMaps.Count == 0 ? null : new List<string>(legacySuggestedMaps)
                };
            }

            if (un.Occurrences.Count == 0)
            {
                // Preserve at least one empty legacy occurrence if we have no quest ids.
                un.Occurrences["legacy:unknown"] = new QuestZoneCatalogFileOccurrenceDto
                {
                    QuestId = string.Empty,
                    ObjectiveId = "legacy:unknown",
                    SuggestedMaps = legacySuggestedMaps.Count == 0 ? null : new List<string>(legacySuggestedMaps)
                };
            }

            v3.UnassignedZones[zoneKv.Key] = un;
        }

        return v3;
    }
}