using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Maps;

namespace NyxsQuestTracker.Server.Indexing;

public sealed partial class QuestIndexProvider
{
    // We treat these synthetic IDs as non-concrete for zone->map suggestions.
    private static bool IsConcreteMapId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
            return false;

        return !mapId.Equals(MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)
            && !mapId.Equals(MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase);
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

        // Normalize whitespace to avoid false negatives on locale strings that may contain
        // non-breaking spaces or other unicode whitespace.
        // This remains strict phrase matching after normalization (no fuzzy heuristics).
        var hay = NormalizeForStrictMatch(text);

        // Ground Zero rule: only match the base phrase "Ground Zero" and always collapse to the
        // single logical map id "sandbox" (we do not attempt to infer Low/High from locale text).
        if (TryMatchExactPhraseBounded(hay, "Ground Zero"))
        {
            matchedMapIds = new[] { "sandbox" };
            return true;
        }

        // Factory default rule: "Factory" implies day unless text explicitly indicates night.
        // This remains strict: exact phrase match + boundary checks.
        if (TryMatchFactoryDefault(hay, prettyNameCandidatesIndex, out matchedMapIds))
        {
            return true;
        }

        // Strict: exact pretty-name match with basic boundary checks (no fuzzy matching).
        // We match case-insensitively and require the pretty name not be adjacent to a letter/digit.
        // Deterministic tie-break: prefer longer names first, then ordinal by name.
        foreach (var kvp in prettyNameCandidatesIndex
                     .OrderByDescending(k => k.Key.Length)
                     .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var pretty = NormalizeForStrictMatch(kvp.Key);
            var mapIds = kvp.Value;

            if (pretty.Length == 0 || mapIds.Count == 0)
                continue;

            var idx = CultureInvariantIndexOf(hay, pretty);
            if (idx < 0)
                continue;

            // boundary checks against original string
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
        // Convert any whitespace to a single ASCII space and collapse repeats.
        // Keep all other characters as-is.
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

        // Trim again in case we collapsed to leading/trailing spaces.
        return new string(chars.ToArray()).Trim();
    }

    private static int CultureInvariantIndexOf(string hay, string needleLower)
    {
        // needleLower is expected lower-cased already.
        // Use OrdinalIgnoreCase search to avoid culture variance.
        return hay.IndexOf(needleLower, StringComparison.OrdinalIgnoreCase);
    }

    private void ObserveQuestZonesWithSuggestions(
        string questId,
        QuestIndexObjectiveDto objective,
        IReadOnlyList<QuestIndexObjectiveLeafDto> leaves,
        MapCatalog? mapCatalog,
        IReadOnlyDictionary<string, List<string>> prettyNameCandidatesIndex)
    {
        if (string.IsNullOrWhiteSpace(questId) || leaves.Count == 0)
            return;

        // Determine if this objective has exactly one concrete resolved sibling map (excluding ExitStatus).
        var siblingConcreteMapIds = leaves
            .Where(l => !string.Equals(l.ConditionType, "ExitStatus", StringComparison.OrdinalIgnoreCase))
            .Select(l => l.Map?.Id)
            .Where(IsConcreteMapId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var siblingSingleConcreteMapId = siblingConcreteMapIds.Count == 1 ? siblingConcreteMapIds[0] : null;

        foreach (var leaf in leaves)
        {
            var conditionType = (leaf.ConditionType ?? string.Empty).Trim();
            if (conditionType.Length == 0)
                continue;

            var zoneType = QuestZoneCatalogFileService.DeriveZoneTypeFromConditionType(conditionType);

            // Primary suggestion: leaf-resolved map if concrete; otherwise (optional) sibling-single-map.
            string? primarySuggestedMapId = IsConcreteMapId(leaf.Map?.Id) ? leaf.Map!.Id : siblingSingleConcreteMapId;
            int primaryScore = IsConcreteMapId(leaf.Map?.Id) ? 10 : (siblingSingleConcreteMapId is not null ? 6 : 0);
            string? primaryReason = IsConcreteMapId(leaf.Map?.Id) ? "leaf_mapref" : (siblingSingleConcreteMapId is not null ? "sibling_single_map" : null);

            
// Locale suggestion: exact pretty-name match in ObjectiveText (weak signal).
// Compute lazily and only for zones that are not already assigned in the zone catalog.
IReadOnlyList<string>? localeMapIds = null;
var localeComputed = false;

IReadOnlyList<string>? GetLocaleMapIds()
{
    if (localeComputed)
    {
        return localeMapIds;
    }

    localeComputed = true;

    if (!string.IsNullOrWhiteSpace(leaf.ObjectiveText)
        && TryMatchPrettyNameCandidatesInText(leaf.ObjectiveText, prettyNameCandidatesIndex, out var matched))
    {
        localeMapIds = matched;
    }

    return localeMapIds;
}void ObserveToken(string? token)
            {
                if (string.IsNullOrWhiteSpace(token))
                    return;

                var z = token.Trim();
                if (z.Length == 0)
                    return;

                // If this zone token is already assigned in the runtime catalog, record the occurrence but skip suggestions/locale work.
                var assignedMapId = _questZoneCatalogFile.TryResolveMapId(z);
                if (!string.IsNullOrWhiteSpace(assignedMapId))
                {
                    if (zoneType == "exit")
                    {
                        _questZoneCatalogFile.ObserveDiscoveredZoneWithoutProvenance(z, zoneType, suggestedMaps: null);
                    }
                    else
                    {
                        _questZoneCatalogFile.ObserveDiscoveredZone(z, zoneType, questId, leaf.ObjectiveId, suggestedMaps: null);
                    }

                    return;
                }


                // Suggestions are a simple list of possible maps (deduped + sorted). Only written for unassigned zones.
                HashSet<string>? maps = null;

                if (!string.IsNullOrWhiteSpace(primarySuggestedMapId) && IsConcreteMapId(primarySuggestedMapId))
                {
                    maps ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    maps.Add(ToLogicalMapId(primarySuggestedMapId)!);
                }

                var localeIds = GetLocaleMapIds();

                if (localeIds is not null)
                {
                    foreach (var id in localeIds)
                    {
                        if (IsConcreteMapId(id))
                        {
                            maps ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            maps.Add(ToLogicalMapId(id)!);
                        }
                    }
                }

                IReadOnlyCollection<string>? suggestedMaps = null;
                if (maps is not null && maps.Count > 0)
                {
                    var list = maps.ToList();
                    list.Sort(StringComparer.OrdinalIgnoreCase);
                    suggestedMaps = list;
                }

                if (zoneType == "exit")
                {
                    _questZoneCatalogFile.ObserveDiscoveredZoneWithoutProvenance(z, zoneType, suggestedMaps: suggestedMaps);
                }
                else
                {
                    _questZoneCatalogFile.ObserveDiscoveredZone(z, zoneType, questId, leaf.ObjectiveId, suggestedMaps: suggestedMaps);
                }
            }

            switch (conditionType)
            {
                case "ConditionZone":
                    ObserveToken(leaf.ZoneId);
                    break;

                case "ConditionInZone":
                case "InZone":
                    if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
                    {
                        foreach (var raw in leaf.ZoneId.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            ObserveToken(raw);
                        }
                    }
                    break;

                case "VisitPlace":
                    ObserveToken(leaf.Target);
                    break;

                case "PlaceBeacon":
                case "LeaveItemAtLocation":
                case "PlaceItem":
                    ObserveToken(leaf.ZoneId);
                    break;

                case "LaunchFlare":
                    ObserveToken(leaf.ZoneId);
                    ObserveToken(leaf.Target);
                    break;

                case "ExitName":
                case "ExitStatus":
                    ObserveToken(leaf.ExitName ?? leaf.Target);
                    break;

                default:
                    break;
            }
        }
    }
}
