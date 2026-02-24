using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Debug-only helper: produces locale-based map guesses for zone tokens that are currently unassigned in the
/// runtime quest-zone catalog file. This does not mutate the catalog; it only reports what the
/// "pretty-name in objective text" matching would suggest.
/// </summary>
[Injectable]
public sealed class UnassignedZoneLocaleGuessService
{
    private readonly QuestZoneCatalogFileService _questZoneCatalogFile;
    private readonly QuestIndexProvider _questIndexProvider;

    /// <summary>
    /// Creates an unassigned-zone locale guess report service.
    /// </summary>
    /// <param name="questZoneCatalogFile">Quest zone catalog service.</param>
    /// <param name="questIndexProvider">Quest index provider.</param>
    public UnassignedZoneLocaleGuessService(
        QuestZoneCatalogFileService questZoneCatalogFile,
        QuestIndexProvider questIndexProvider)
    {
        _questZoneCatalogFile = questZoneCatalogFile;
        _questIndexProvider = questIndexProvider;
    }

    /// <summary>
    /// Builds a best-effort locale matching report for currently unassigned zones.
    /// </summary>
    /// <param name="maxEvidencePerZone">Maximum evidence entries to retain per zone.</param>
    public ZoneLocaleGuessReport BuildReport(int maxEvidencePerZone = 3)
    {
        _questZoneCatalogFile.LoadOrCreate();
        var snapshot = _questZoneCatalogFile.GetSnapshot();

        var unassigned = snapshot.UnassignedZones ?? new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase);
        if (unassigned.Count == 0)
        {
            return new ZoneLocaleGuessReport(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                UnassignedZoneCount: 0,
                MappedZoneCount: 0,
                AmbiguousZoneCount: 0,
                UnknownZoneCount: 0,
                Zones: Array.Empty<ZoneLocaleGuessZone>());
        }

        // Use the existing quest index (cached); do not rebuild unless missing.
        var index = _questIndexProvider.GetOrBuild(forceRebuild: false, trigger: "debug_zone_locale_guess");
        var objectiveTextByObjectiveId = BuildObjectiveTextIndex(index);

        // IMPORTANT:
        // We intentionally do NOT depend on SPT's location DB at runtime for this debug report.
        // The server's base behavior uses a fixed canonical map list; we mirror that here by
        // building pretty-name candidates from MapDisplayNameResolver only.
        var prettyNameCandidatesIndex = BuildPrettyNameCandidatesIndexFromDisplayNames();

        var zones = new List<ZoneLocaleGuessZone>(unassigned.Count);

        var mapped = 0;
        var ambiguousCount = 0;
        var unknown = 0;

        foreach (var zoneId in unassigned.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var zone = unassigned[zoneId] ?? new QuestZoneCatalogFileUnassignedZoneDto();
            var occurrences = zone.Occurrences ?? new Dictionary<string, QuestZoneCatalogFileOccurrenceDto>(StringComparer.OrdinalIgnoreCase);

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var evidence = new List<ZoneLocaleGuessEvidence>();

            foreach (var occKey in occurrences.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                var occ = occurrences[occKey];
                var objectiveId = (occ?.ObjectiveId ?? occKey ?? string.Empty).Trim();
                if (objectiveId.Length == 0)
                {
                    continue;
                }

                if (!objectiveTextByObjectiveId.TryGetValue(objectiveId, out var text) || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                if (!TryMatchPrettyNameCandidatesInText(text, prettyNameCandidatesIndex, out var matchedMapIds) || matchedMapIds is null || matchedMapIds.Count == 0)
                {
                    continue;
                }

                foreach (var mid in matchedMapIds)
                {
                    var logical = ToLogicalMapId(mid) ?? mid;
                    if (string.IsNullOrWhiteSpace(logical))
                    {
                        continue;
                    }

                    if (!counts.TryGetValue(logical!, out var c))
                    {
                        counts[logical!] = 1;
                    }
                    else
                    {
                        counts[logical!] = c + 1;
                    }
                }

                if (evidence.Count < maxEvidencePerZone)
                {
                    evidence.Add(new ZoneLocaleGuessEvidence(
                        ObjectiveId: objectiveId,
                        QuestId: occ?.QuestId,
                        ObjectiveText: text,
                        MatchedMapIds: matchedMapIds.Select(ToLogicalMapId).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
                }
            }

            string? bestGuessMapId = null;
            if (counts.Count > 0)
            {
                bestGuessMapId = counts
                    .OrderByDescending(kv => kv.Value)
                    .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .First().Key;
            }

            var status = counts.Count switch
            {
                0 => "Unknown",
                1 => "Mapped",
                _ => "Ambiguous"
            };

            if (status == "Mapped") mapped++;
            else if (status == "Ambiguous") ambiguousCount++;
            else unknown++;

            zones.Add(new ZoneLocaleGuessZone(
                ZoneId: zoneId,
                ZoneType: zone.Type,
                Status: status,
                BestGuessMapId: bestGuessMapId,
                CandidateCounts: counts
                    .OrderByDescending(kv => kv.Value)
                    .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                Evidence: evidence));
        }

        return new ZoneLocaleGuessReport(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            UnassignedZoneCount: unassigned.Count,
            MappedZoneCount: mapped,
            AmbiguousZoneCount: ambiguousCount,
            UnknownZoneCount: unknown,
            Zones: zones);
    }

    private static Dictionary<string, string?> BuildObjectiveTextIndex(QuestIndexResponseDto index)
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var quest in index.Quests)
        {
            foreach (var obj in quest.Objectives)
            {
                foreach (var leaf in obj.Leaves)
                {
                    if (string.IsNullOrWhiteSpace(leaf.ObjectiveId))
                    {
                        continue;
                    }

                    dict[leaf.ObjectiveId] = leaf.ObjectiveText;
                }
            }
        }

        return dict;
    }

    private static IReadOnlyDictionary<string, List<string>> BuildPrettyNameCandidatesIndexFromDisplayNames()
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        void Add(string key, string mapId)
        {
            var k = (key ?? string.Empty).Trim();
            if (k.Length == 0)
            {
                return;
            }

            var id = (mapId ?? string.Empty).Trim();
            if (id.Length == 0)
            {
                return;
            }

            if (!result.TryGetValue(k, out var list))
            {
                list = new List<string>();
                result[k] = list;
            }

            if (!list.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(id);
            }
        }

        // Use the fixed display-name registry (stable across installs).
        foreach (var display in MapDisplayNameResolver.AllDisplayNames())
        {
            var pretty = (display ?? string.Empty).Trim();
            if (pretty.Length == 0)
            {
                continue;
            }

            var canonical = MapDisplayNameResolver.TryGetCanonicalMapId(pretty);
            if (string.IsNullOrWhiteSpace(canonical))
            {
                continue;
            }

            Add(pretty, canonical!);

            var baseKey = TryGetBasePrettyName(pretty);
            if (!string.IsNullOrWhiteSpace(baseKey))
            {
                Add(baseKey!, canonical!);
            }
        }

        // Also allow canonical ids directly (useful for objectives that embed ids).
        foreach (var id in MapIdentityRegistry.CanonicalIdsInUiOrder)
        {
            Add(id, id);
        }

        return result;
    }

    private static string? ToLogicalMapId(string? concreteMapId)
    {
        if (string.IsNullOrWhiteSpace(concreteMapId))
        {
            return null;
        }

        // Collapse Ground Zero variants to a single logical id.
        if (concreteMapId.Equals("sandbox_high", StringComparison.OrdinalIgnoreCase))
        {
            return "sandbox";
        }

        if (concreteMapId.Equals("sandbox_low", StringComparison.OrdinalIgnoreCase))
        {
            return "sandbox";
        }

        return concreteMapId;
    }

    private static bool TryMatchPrettyNameCandidatesInText(
        string? text,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex,
        out IReadOnlyList<string>? matchedMapIds)
    {
        matchedMapIds = null;

        if (string.IsNullOrWhiteSpace(text) || prettyNameCandidatesIndex.Count == 0)
            return false;

        var hay = NormalizeForStrictMatch(text);

        if (TryMatchExactPhraseBounded(hay, "Ground Zero"))
        {
            matchedMapIds = new[] { "sandbox" };
            return true;
        }

        if (TryMatchFactoryDefault(hay, prettyNameCandidatesIndex, out matchedMapIds))
        {
            return true;
        }

        foreach (var kvp in prettyNameCandidatesIndex
                     .OrderByDescending(k => k.Key.Length)
                     .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var pretty = NormalizeForStrictMatch(kvp.Key);
            var mapIds = kvp.Value;

            if (pretty.Length == 0 || mapIds.Count == 0)
                continue;

            var idx = hay.IndexOf(pretty, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                continue;

            var beforeOk = idx == 0 || !char.IsLetterOrDigit(hay[idx - 1]);
            var afterPos = idx + pretty.Length;
            var afterOk = afterPos >= hay.Length || !char.IsLetterOrDigit(hay[afterPos]);

            if (!beforeOk || !afterOk)
                continue;

            matchedMapIds = mapIds;
            return true;
        }

        return false;
    }

    private static bool TryMatchFactoryDefault(
        string hay,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex,
        out IReadOnlyList<string>? matchedMapIds)
    {
        matchedMapIds = null;

        if (string.IsNullOrWhiteSpace(hay))
            return false;

        if (!TryMatchExactPhraseBounded(hay, "Factory"))
            return false;

        var mentionsNight = TryMatchExactPhraseBounded(hay, "Night");

        if (!prettyNameCandidatesIndex.TryGetValue("Factory", out var candidates) || candidates.Count == 0)
        {
            return false;
        }

        var night = candidates.FirstOrDefault(id => id.Contains("night", StringComparison.OrdinalIgnoreCase));
        var day = candidates.FirstOrDefault(id => id.Contains("day", StringComparison.OrdinalIgnoreCase));

        if (mentionsNight && !string.IsNullOrWhiteSpace(night))
        {
            matchedMapIds = new[] { night! };
            return true;
        }

        if (!string.IsNullOrWhiteSpace(day))
        {
            matchedMapIds = new[] { day! };
            return true;
        }

        matchedMapIds = new[] { candidates.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).First() };
        return true;
    }

    private static bool TryMatchExactPhraseBounded(string hay, string phrase)
    {
        if (string.IsNullOrWhiteSpace(hay) || string.IsNullOrWhiteSpace(phrase))
            return false;

        var start = 0;
        while (true)
        {
            var idx = hay.IndexOf(phrase, start, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                return false;

            var beforeOk = idx == 0 || !char.IsLetterOrDigit(hay[idx - 1]);
            var afterPos = idx + phrase.Length;
            var afterOk = afterPos >= hay.Length || !char.IsLetterOrDigit(hay[afterPos]);

            if (beforeOk && afterOk)
                return true;

            start = idx + 1;
            if (start >= hay.Length)
                return false;
        }
    }

    private static string NormalizeForStrictMatch(string value)
    {
        var s = value.Trim();
        if (s.Length == 0)
        {
            return string.Empty;
        }

        var chars = new List<char>(s.Length);
        var lastWasSpace = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    chars.Add(' ');
                    lastWasSpace = true;
                }
                continue;
            }

            chars.Add(ch);
            lastWasSpace = false;
        }

        return new string(chars.ToArray()).Trim();
    }

    private static string? TryGetBasePrettyName(string prettyName)
    {
        if (string.IsNullOrWhiteSpace(prettyName))
        {
            return null;
        }

        var name = prettyName.Trim();
        var suffixes = new[] { " (Day)", " (Night)", " (Low)", " (High)", "(Day)", "(Night)", "(Low)", "(High)" };
        foreach (var s in suffixes)
        {
            if (name.EndsWith(s, StringComparison.OrdinalIgnoreCase))
            {
                var baseName = name.Substring(0, name.Length - s.Length).Trim();
                return baseName.Length == 0 ? null : baseName;
            }
        }

        return null;
    }
}

/// <summary>Serializable DTO returned by the debug endpoint.</summary>
public sealed record ZoneLocaleGuessReport(
    string GeneratedAtUtc,
    int UnassignedZoneCount,
    int MappedZoneCount,
    int AmbiguousZoneCount,
    int UnknownZoneCount,
    IReadOnlyList<ZoneLocaleGuessZone> Zones);

/// <summary>
/// One unassigned zone and its locale-match candidates.
/// </summary>
/// <param name="ZoneId">Zone identifier.</param>
/// <param name="ZoneType">Optional zone type string.</param>
/// <param name="Status">Resolution status (Mapped/Ambiguous/Unknown).</param>
/// <param name="BestGuessMapId">Best-guess map id when available.</param>
/// <param name="CandidateCounts">Candidate map ids with match counts.</param>
/// <param name="Evidence">Evidence entries supporting the candidate set.</param>
public sealed record ZoneLocaleGuessZone(
    string ZoneId,
    string? ZoneType,
    string Status,
    string? BestGuessMapId,
    IReadOnlyDictionary<string, int> CandidateCounts,
    IReadOnlyList<ZoneLocaleGuessEvidence> Evidence);

/// <summary>
/// Evidence row used by zone-locale guess reports.
/// </summary>
/// <param name="ObjectiveId">Objective id contributing the match.</param>
/// <param name="QuestId">Optional quest id containing the objective.</param>
/// <param name="ObjectiveText">Objective text searched for map names.</param>
/// <param name="MatchedMapIds">Matched candidate map ids.</param>
public sealed record ZoneLocaleGuessEvidence(
    string ObjectiveId,
    string? QuestId,
    string ObjectiveText,
    IReadOnlyList<string> MatchedMapIds);
