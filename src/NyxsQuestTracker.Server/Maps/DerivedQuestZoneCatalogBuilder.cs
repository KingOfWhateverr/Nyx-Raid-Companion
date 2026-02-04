using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Builds a best-effort zone-to-map catalog from quest objective leaves and their resolved locale text.
/// <para>
/// The output is deterministic and inspectable, but not authoritative.
/// </para>
/// </summary>
[Injectable]
public sealed class DerivedQuestZoneCatalogBuilder
{
    private const int EvidenceCapPerZone = 3;

    private readonly Dictionary<string, HashSet<string>> _zoneToCandidateMaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DerivedZoneEvidenceDto>> _evidence = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Clears all accumulated evidence.
    /// </summary>
    public void Reset()
    {
        _zoneToCandidateMaps.Clear();
        _evidence.Clear();
    }

    /// <summary>
    /// Observes all objective leaves for one quest and accumulates zone-to-map evidence.
    /// </summary>
    public void ObserveQuest(string questId, IReadOnlyList<QuestIndexObjectiveDto> objectives, MapCatalog? catalog)
    {
        if (objectives.Count == 0)
        {
            return;
        }

        foreach (var obj in objectives)
        {
            foreach (var leaf in obj.Leaves)
            {
                ObserveLeaf(questId, leaf, catalog);
            }
        }
    }

    /// <summary>
    /// Builds a snapshot of the derived catalog and persists it to disk.
    /// </summary>
    public DerivedZoneCatalogSnapshotDto BuildAndPersistSnapshot()
    {
        var zoneCandidates = new HashSet<string>(_zoneToCandidateMaps.Keys, StringComparer.OrdinalIgnoreCase);

        var zoneToMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in _zoneToCandidateMaps.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var zoneId = kv.Key;
            var maps = kv.Value.ToList();
            maps.Sort(StringComparer.OrdinalIgnoreCase);

            if (maps.Count == 1)
            {
                zoneToMap[zoneId] = maps[0];
            }
            else if (maps.Count > 1)
            {
                ambiguous[zoneId] = maps;
            }
        }

        var unknownCount = zoneCandidates.Count - zoneToMap.Count - ambiguous.Count;

        var snapshot = new DerivedZoneCatalogSnapshotDto(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            ZoneCandidateCount: zoneCandidates.Count,
            MappedZoneCount: zoneToMap.Count,
            AmbiguousZoneCount: ambiguous.Count,
            UnknownZoneCount: Math.Max(0, unknownCount),
            ZoneToMap: zoneToMap,
            AmbiguousZones: ambiguous,
            SampleEvidence: new Dictionary<string, IReadOnlyList<DerivedZoneEvidenceDto>>(
                _evidence.ToDictionary(k => k.Key, v => (IReadOnlyList<DerivedZoneEvidenceDto>)v.Value),
                StringComparer.OrdinalIgnoreCase)
        );

        PersistLatest(snapshot);
        return snapshot;
    }

    private void ObserveLeaf(string questId, QuestIndexObjectiveLeafDto leaf, MapCatalog? catalog)
    {
        var conditionType = (leaf.ConditionType ?? string.Empty).Trim();
        if (conditionType.Length == 0)
        {
            return;
        }

        var zoneTokens = ExtractZoneTokens(conditionType, leaf);
        if (zoneTokens.Count == 0)
        {
            return;
        }

        var objectiveText = NormalizeText(leaf.ObjectiveText);
        if (objectiveText.Length == 0)
        {
            return;
        }

        var mapHint = TryResolveSingleMapHint(objectiveText, catalog);
        if (mapHint is null)
        {
            return;
        }

        var (mapId, mapName) = mapHint.Value;

        foreach (var zoneId in zoneTokens)
        {
            if (!_zoneToCandidateMaps.TryGetValue(zoneId, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _zoneToCandidateMaps[zoneId] = set;
            }

            set.Add(mapId);

            if (!_evidence.TryGetValue(zoneId, out var list))
            {
                list = new List<DerivedZoneEvidenceDto>();
                _evidence[zoneId] = list;
            }

            if (list.Count < EvidenceCapPerZone)
            {
                list.Add(new DerivedZoneEvidenceDto(
                    QuestId: questId,
                    ConditionType: conditionType,
                    MatchedMapId: mapId,
                    MatchedMapName: mapName,
                    ObjectiveText: leaf.ObjectiveText ?? string.Empty
                ));
            }
        }
    }

    private static List<string> ExtractZoneTokens(string conditionType, QuestIndexObjectiveLeafDto leaf)
    {
        // We only include condition types that are known to encode quest trigger zones.
        // This is intentionally conservative.
        var tokens = new List<string>();

        static void AddToken(List<string> list, string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var t = part.Trim();
                if (t.Length > 0)
                {
                    list.Add(t);
                }
            }
        }

        switch (conditionType)
        {
            case "LeaveItemAtLocation":
            case "PlaceBeacon":
            case "PlaceItem":
                AddToken(tokens, leaf.ZoneId);
                break;

            case "VisitPlace":
                AddToken(tokens, leaf.Target);
                break;

            case "InZone":
                AddToken(tokens, leaf.ZoneId);
                break;

            case "LaunchFlare":
                // Some schemas use zoneId, others use target.
                AddToken(tokens, leaf.ZoneId);
                AddToken(tokens, leaf.Target);
                break;
        }

        return tokens;
    }

    private static string NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var normalized = text.Replace('\u00A0', ' ').Trim();
        normalized = Regex.Replace(normalized, "\\s+", " ");
        return normalized.Trim();
    }

    private static (string MapId, string MapName)? TryResolveSingleMapHint(string objectiveText, MapCatalog? catalog)
    {
        // 1) High-precision trailing "on|in|at <MapName>" pattern.
        var trailing = TryResolveTrailingPreposition(objectiveText, catalog);
        if (trailing is not null)
        {
            return trailing;
        }

        // 2) Mention scan. Only accept when exactly one canonical map id is mentioned.
        var mentions = FindMentionedMapIds(objectiveText, catalog);
        if (mentions.Count != 1)
        {
            return null;
        }

        var mapId = mentions[0];
        var mapName = MapDisplayNameResolver.TryGetDisplayName(mapId) ?? mapId;
        return (mapId, mapName);
    }

    private static (string MapId, string MapName)? TryResolveTrailingPreposition(string text, MapCatalog? catalog)
    {
        var m = Regex.Match(text, @"(?i)\b(?:on|in|at)\s+(?<name>[^.?!\]\)\}]+)\s*$");
        if (!m.Success)
        {
            return null;
        }

        var candidate = m.Groups["name"].Value.Trim();
        candidate = candidate.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '"', '\'');
        candidate = candidate.TrimStart('"', '\'');
        if (candidate.StartsWith("the ", StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[4..].Trim();
        }

        if (candidate.Length == 0)
        {
            return null;
        }

        if (catalog is not null)
        {
            if (catalog.AliasToMapId.TryGetValue(candidate, out var id) && !string.IsNullOrWhiteSpace(id))
            {
                var name = catalog.MapsById.TryGetValue(id, out var entry) ? entry.Name : null;
                return (id, name ?? MapDisplayNameResolver.TryGetDisplayName(id) ?? candidate);
            }

            if (catalog.MapsById.TryGetValue(candidate, out var byId))
            {
                return (byId.MapId, byId.Name ?? MapDisplayNameResolver.TryGetDisplayName(byId.MapId) ?? candidate);
            }
        }

        var canonical = MapDisplayNameResolver.TryGetCanonicalMapId(candidate);
        if (!string.IsNullOrWhiteSpace(canonical))
        {
            var pretty = MapDisplayNameResolver.TryGetDisplayName(canonical) ?? candidate;
            return (canonical, pretty);
        }

        return null;
    }

    private static List<string> FindMentionedMapIds(string text, MapCatalog? catalog)
    {
        // We detect mentions by scanning for known map display names.
        // Then we convert them to canonical ids via MapDisplayNameResolver and/or MapCatalog aliases.
        var hits = new List<(int Index, string MapId)>();

        // Built-in pretty names.
        foreach (var pretty in MapDisplayNameResolver.AllDisplayNames())
        {
            var escaped = Regex.Escape(pretty);
            var match = Regex.Match(text, $"(?i)(?<!\\w){escaped}(?!\\w)");
            if (match.Success)
            {
                var id = MapDisplayNameResolver.TryGetCanonicalMapId(pretty);
                if (!string.IsNullOrWhiteSpace(id))
                {
                    hits.Add((match.Index, id));
                }
            }
        }

        if (catalog is not null)
        {
            foreach (var kv in catalog.AliasToMapId)
            {
                var alias = kv.Key;
                if (alias.Length < 3 || alias.Length > 40)
                {
                    continue;
                }

                if (alias.Any(ch => ch == '_' || ch == '/'))
                {
                    continue;
                }

                var escaped = Regex.Escape(alias);
                var match = Regex.Match(text, $"(?i)(?<!\\w){escaped}(?!\\w)");
                if (match.Success)
                {
                    var id = kv.Value;
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        hits.Add((match.Index, id));
                    }
                }
            }
        }

        if (hits.Count == 0)
        {
            return new List<string>();
        }

        hits.Sort((a, b) => a.Index.CompareTo(b.Index));
        var distinct = hits
            .Select(h => h.MapId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return distinct;
    }

    private static void PersistLatest(DerivedZoneCatalogSnapshotDto snapshot)
    {
        try
        {
            var dataDir = ModPathResolver.EnsureDataDirectory();
            var path = Path.Combine(dataDir, "derived_zone_catalog_latest.json");
            var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort persistence.
        }
    }
}
