using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Manages loading of the disk-backed quest zone catalog (<c>data/quest-zones.json</c>).
/// <para>
/// If the runtime catalog is missing, it is provisioned by copying the shipped
/// <c>Assets/quest-zones.master.json</c> file.
/// </para>
/// </summary>
[Injectable]
public sealed class QuestZoneCatalogFileService
{
    private const string RuntimeFileName = "quest-zones.json";
    private const string MasterFileRelativePath = "Assets/quest-zones.master.json";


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
    /// Loads the runtime catalog.
    /// This method is safe to call multiple times.
    /// </summary>
    public void LoadOrCreate()
    {
        lock (_gate)
        {
            EnsureRuntimeFileExists();

            _catalog = LoadUnsafe();
            _lastLoadedUtc = DateTime.UtcNow;
            _lastPersistedHash = ComputeHash(SerializeDeterministic(_catalog));
            _newZonesSinceLoad = 0;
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
        throw new NotSupportedException("Runtime mutation of quest-zones.json is disabled.");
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
                var map = kv.Value;
                if (map is null)
                {
                    continue;
                }

                if (!MapContainsZoneId(map, key))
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
    /// Attempts to resolve a zone id to all candidate map ids from the disk-backed catalog.
    /// <para>
    /// Unlike <see cref="TryResolveMapId(string)"/>, this method does not treat multiple matches as an error.
    /// It returns every map bucket that contains the zone token.
    /// </para>
    /// </summary>
    /// <param name="zoneId">Zone identifier token.</param>
    /// <returns>Candidate map ids (may be empty).</returns>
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

        lock (_gate)
        {
            var results = new List<string>();

            foreach (var kv in _catalog.Maps)
            {
                var mapId = kv.Key;
                var map = kv.Value;
                if (map is null)
                {
                    continue;
                }

                if (!MapContainsZoneId(map, key))
                {
                    continue;
                }

                results.Add(mapId);
            }

            if (results.Count <= 1)
            {
                return results;
            }

            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results;
        }
    }

    /// <summary>
    /// Attempts to resolve a zone id to an assigned map id, using quest/condition provenance to break ties.
    /// <para>
    /// This is primarily used for quest-item tpl tokens, where the same tpl can legitimately appear under multiple maps
    /// across different quests (e.g., reusable "documents" quest items).
    /// </para>
    /// </summary>
    /// <param name="zoneId">Zone identifier token.</param>
    /// <param name="questId">Owning quest id.</param>
    /// <param name="conditionId">Condition id within the quest.</param>
    /// <returns>Resolved map id, or <c>null</c> when unknown or ambiguous.</returns>
    public string? TryResolveMapId(string zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(conditionId))
        {
            return null;
        }

        var key = zoneId.Trim();
        var q = questId.Trim();
        var c = conditionId.Trim();
        if (key.Length == 0 || q.Length == 0 || c.Length == 0)
        {
            return null;
        }

        lock (_gate)
        {
            string? foundMapId = null;

            foreach (var kv in _catalog.Maps)
            {
                var mapId = kv.Key;
                var map = kv.Value;
                if (map is null)
                {
                    continue;
                }

                if (!TryMapContainsZoneOccurrence(map, key, q, c))
                {
                    continue;
                }

                if (foundMapId is null)
                {
                    foundMapId = mapId;
                    continue;
                }

                // Ambiguous: the same zone occurrence appears under multiple maps.
                return null;
            }

            return foundMapId;
        }
    }

    /// <summary>
    /// Attempts to resolve a zone id to all candidate map ids using quest/condition provenance.
    /// <para>
    /// When the same token exists under multiple maps (common for quest-item tpls and some shared zone tokens),
    /// this method returns the full candidate set instead of treating it as ambiguous.
    /// </para>
    /// </summary>
    /// <param name="zoneId">Zone identifier token.</param>
    /// <param name="questId">Owning quest id.</param>
    /// <param name="conditionId">Condition id within the quest.</param>
    /// <returns>Candidate map ids (may be empty).</returns>
    public IReadOnlyList<string> TryResolveMapIds(string zoneId, string questId, string conditionId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(conditionId))
        {
            return Array.Empty<string>();
        }

        var key = zoneId.Trim();
        var q = questId.Trim();
        var c = conditionId.Trim();
        if (key.Length == 0 || q.Length == 0 || c.Length == 0)
        {
            return Array.Empty<string>();
        }

        lock (_gate)
        {
            var results = new List<string>();

            foreach (var kv in _catalog.Maps)
            {
                var mapId = kv.Key;
                var map = kv.Value;
                if (map is null)
                {
                    continue;
                }

                if (!TryMapContainsZoneOccurrence(map, key, q, c))
                {
                    continue;
                }

                results.Add(mapId);
            }

            if (results.Count <= 1)
            {
                return results;
            }

            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results;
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
        IReadOnlyCollection<string>? suggestedMaps = null,
        bool? questItem = null)
    {
        return ObserveDiscoveredZoneInternal(zoneId, zoneType, questId, objectiveId, suggestedMaps, questItem);
    }

    /// <summary>
    /// Observes a discovered zone token without quest/objective provenance.
    /// This is primarily used for static map-scoped tokens such as exits.
    /// </summary>
    public bool ObserveDiscoveredZoneWithoutProvenance(
        string zoneId,
        string zoneType,
        IReadOnlyCollection<string>? suggestedMaps = null,
        bool? questItem = null)
    {
        return ObserveDiscoveredZoneInternal(zoneId, zoneType, questId: null, objectiveId: null, suggestedMaps, questItem);
    }

    private bool ObserveDiscoveredZoneInternal(
        string zoneId,
        string zoneType,
        string? questId,
        string? objectiveId,
        IReadOnlyCollection<string>? suggestedMaps,
        bool? questItem)
    {
        throw new NotSupportedException("Runtime mutation of quest-zones.json is disabled.");
    }


    /// <summary>
    /// Ensures a zone token is explicitly mapped under a concrete map id.
    /// This is used for static catalog entries (for example, map extracts) that do not carry quest/objective provenance.
    /// </summary>
    public bool EnsureMappedZone(string mapId, string zoneId, string zoneType)
    {
        throw new NotSupportedException("Runtime mutation of quest-zones.json is disabled.");
    }
    /// <summary>
    /// Ensures the catalog contains empty map buckets for every canonical EFT location id.
    /// Structural only (no guessing) and makes manual curation easier.
    /// </summary>
    public bool EnsureMapBuckets(IEnumerable<string> canonicalMapIds)
    {
        throw new NotSupportedException("Runtime mutation of quest-zones.json is disabled.");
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
            "ExitName" or "ExitStatus" => "extract",
            _ => "unknown"
        };
    }

    private static bool MergeZone(
        QuestZoneCatalogFileZoneDto zone,
        string zoneType,
        string? questId,
        string? objectiveId,
        IReadOnlyCollection<string>? suggestedMaps,
        bool? questItem)
    {
        var changed = false;

        // Preserve quest-item marker once set.
        if (questItem == true && zone.QuestItem != true)
        {
            zone.QuestItem = true;
            changed = true;
        }

        // Assigned zone provenance is grouped by questId then conditionId.
        if (!string.IsNullOrWhiteSpace(questId) && !string.IsNullOrWhiteSpace(objectiveId))
        {
            zone.Quests ??= new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(StringComparer.OrdinalIgnoreCase);

            if (!zone.Quests.TryGetValue(questId, out var conditions))
            {
                conditions = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
                zone.Quests[questId] = conditions;
                changed = true;
            }

            var conditionId = objectiveId.StartsWith(questId + ":", StringComparison.OrdinalIgnoreCase)
                ? objectiveId[(questId.Length + 1)..]
                : objectiveId;

            if (!conditions.ContainsKey(conditionId))
            {
                conditions[conditionId] = new QuestZoneCatalogFileConditionOccurrenceDto { ConditionId = conditionId };
                changed = true;
            }
        }

        return changed;
    }

    private static bool MergeUnassigned(
        QuestZoneCatalogFileUnassignedZoneDto unassigned,
        string zoneType,
        string? questId,
        string? objectiveId,
        IReadOnlyCollection<string>? suggestedMaps,
        bool? questItem)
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

        // Preserve quest-item marker once set.
        if (questItem == true && unassigned.QuestItem != true)
        {
            unassigned.QuestItem = true;
            changed = true;
        }

        QuestZoneCatalogFileOccurrenceDto? occ = null;
        if (!string.IsNullOrWhiteSpace(objectiveId))
        {
            if (!unassigned.Occurrences.TryGetValue(objectiveId, out occ))
            {
                occ = new QuestZoneCatalogFileOccurrenceDto { QuestId = questId ?? string.Empty, ObjectiveId = objectiveId };
                unassigned.Occurrences[objectiveId] = occ;
                changed = true;
            }
            else if (!string.IsNullOrWhiteSpace(questId) && !string.Equals(occ.QuestId, questId, StringComparison.OrdinalIgnoreCase))
            {
                // Objective ids are stable (<QuestId>:<ConditionId>), so mismatches indicate stale data.
                // Keep the first-seen quest id unless it was empty.
                if (string.IsNullOrWhiteSpace(occ.QuestId))
                {
                    occ.QuestId = questId;
                    changed = true;
                }
            }
        }

        var normalized = NormalizeSuggestedMaps(suggestedMaps, unassigned.QuestItem);
        if (normalized is null)
        {
            if (occ is not null && occ.SuggestedMaps is not null)
            {
                occ.SuggestedMaps = null;
                changed = true;
            }

            return changed;
        }

        if (occ is null)
        {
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

    private static List<string>? NormalizeSuggestedMaps(IReadOnlyCollection<string>? suggestedMaps,
        bool? questItem)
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

    private static bool MapContainsZoneId(QuestZoneCatalogFileMapDto map, string zoneId)
    {
        foreach (var bucket in map.Values)
        {
            if (bucket.ContainsKey(zoneId))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryMapContainsZoneOccurrence(
        QuestZoneCatalogFileMapDto map,
        string zoneId,
        string questId,
        string conditionId)
    {
        foreach (var bucket in map.Values)
        {
            if (!bucket.TryGetValue(zoneId, out var zone) || zone is null)
            {
                continue;
            }

            if (zone.Quests is null)
            {
                continue;
            }

            if (!zone.Quests.TryGetValue(questId, out var conditions) || conditions is null)
            {
                continue;
            }

            if (conditions.ContainsKey(conditionId))
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureRuntimeFileExists()
    {
        var dataDir = ModPathResolver.EnsureDataDirectory();
        var runtimePath = Path.Combine(dataDir, RuntimeFileName);
        if (File.Exists(runtimePath))
        {
            return;
        }

        var assemblyDir = ModPathResolver.GetAssemblyDirectory();
        var masterPath = Path.Combine(assemblyDir, MasterFileRelativePath);
        if (!File.Exists(masterPath))
        {
            var message =
                $"[Nyx''s Quest Tracker] Quest zone catalog missing. Runtime file not found at '{runtimePath}' and master file not found at '{masterPath}'.";
            _logger.Error(message);
            throw new InvalidOperationException(message);
        }

        File.Copy(masterPath, runtimePath, overwrite: false);
    }

    private QuestZoneCatalogFileDto LoadUnsafe()
    {
        var dataDir = ModPathResolver.EnsureDataDirectory();
        var runtimePath = Path.Combine(dataDir, RuntimeFileName);

        var dto = TryLoadCatalog(runtimePath);
        if (dto is not null)
        {
            return dto;
        }

        var message = $"[Nyx''s Quest Tracker] Failed to read quest zone catalog from '{runtimePath}'.";
        _logger.Error(message);
        throw new InvalidOperationException(message);
    }

    private static QuestZoneCatalogFileDto? TryLoadCatalog(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var dto = JsonSerializer.Deserialize<QuestZoneCatalogFileDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return dto is not null && dto.Version >= 3 ? dto : null;
        }
        catch
        {
            return null;
        }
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
            var orderedMap = new QuestZoneCatalogFileMapDto();

            foreach (var zoneType in map.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var sourceBucket = map[zoneType] ?? new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
                var orderedBucket = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);

                foreach (var zoneId in sourceBucket.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
                {
                    var zone = sourceBucket[zoneId] ?? new QuestZoneCatalogFileZoneDto();

                    var orderedZone = new QuestZoneCatalogFileZoneDto
                    {
                        QuestItem = zone.QuestItem,
                        Quests = OrderAssignedQuests(zone.Quests)
                    };

                    if (orderedZone.Quests is not null && orderedZone.Quests.Count == 0)
                    {
                        orderedZone.Quests = null;
                    }

                    orderedBucket[zoneId] = orderedZone;
                }

                orderedMap[zoneType] = orderedBucket;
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

    private static Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? OrderAssignedQuests(
        IDictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? quests)
    {
        if (quests is null || quests.Count == 0)
        {
            return null;
        }

        var ordered = new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var questId in quests.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var conditions = quests[questId] ?? new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            var orderedConditions = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var conditionId in conditions.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                orderedConditions[conditionId] = new QuestZoneCatalogFileConditionOccurrenceDto { ConditionId = conditionId };
            }

            ordered[questId] = orderedConditions;
        }

        return ordered;
    }

    private static Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? CloneAssignedQuests(
        IDictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>? quests)
    {
        if (quests is null)
        {
            return null;
        }

        var cloned = new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var questKv in quests)
        {
            var conditions = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            if (questKv.Value is not null)
            {
                foreach (var conditionKv in questKv.Value)
                {
                    conditions[conditionKv.Key] = new QuestZoneCatalogFileConditionOccurrenceDto { ConditionId = conditionKv.Value?.ConditionId ?? conditionKv.Key };
                }
            }

            cloned[questKv.Key] = conditions;
        }

        return cloned;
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
                // Occurrences do not carry zone-level metadata like QuestItem; only zone entries do.
                SuggestedMaps = includeSuggestions ? NormalizeSuggestedMaps(src.SuggestedMaps, null) : null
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
            var mapDto = new QuestZoneCatalogFileMapDto();

            foreach (var typeKv in map)
            {
                var bucket = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
                foreach (var zoneKv in typeKv.Value)
                {
                    var z = zoneKv.Value ?? new QuestZoneCatalogFileZoneDto();
                    bucket[zoneKv.Key] = new QuestZoneCatalogFileZoneDto
                    {
                        QuestItem = z.QuestItem,
                        Quests = CloneAssignedQuests(z.Quests)
                    };
                }

                mapDto[typeKv.Key] = bucket;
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

}
