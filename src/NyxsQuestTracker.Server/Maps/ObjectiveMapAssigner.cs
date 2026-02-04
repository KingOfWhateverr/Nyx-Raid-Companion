using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SPTarkov.DI.Annotations;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Determines the synthetic or concrete map reference for an objective leaf based on its <c>conditionType</c>
/// and a small set of well-known parameters (zoneId/target).
/// </summary>
[Injectable]
public sealed class ObjectiveMapAssigner
{
    private readonly ObjectiveMapTables _tables;
    private readonly MapLocaleResolver _mapLocale;
    /// <summary>Creates a map assigner backed by zone and exit lookup tables.</summary>
    /// <param name="tables">Lookup tables used for zone-to-map and exit-to-map resolution.</param>
    /// <param name="mapLocale">Locale-backed map display name resolver used for objective-text hint matching.</param>
    public ObjectiveMapAssigner(ObjectiveMapTables tables, MapLocaleResolver mapLocale)
    {
        _tables = tables;
        _mapLocale = mapLocale;
    }
    /// <summary>
    /// Resolves the most appropriate map reference for a flattened objective leaf.
    /// Returns synthetic buckets (e.g. AnyLocation/Unresolved) when no concrete map can be inferred.
    /// </summary>
    /// <param name="leaf">Objective leaf to resolve.</param>
    /// <returns>Map reference for grouping/filtering.</returns>
    public MapRefDto ResolveMap(QuestIndexObjectiveLeafDto leaf)
    {
        var type = (leaf.ConditionType ?? string.Empty).Trim();

        // Arena condition types: the known ones are ArenaGameMode, ArenaMatchPlace, ArenaPlayerInTeamPlace,
        // but any condition prefixed by "Arena" should be grouped under the Arena synthetic map.
        if (type.StartsWith("Arena", StringComparison.OrdinalIgnoreCase))
        {
            return ObjectiveMapTables.Arena();
        }

        // Top-level AvailableForFinish condition types
        MapRefDto resolved;
        switch (type)
        {
            case "FindItem":
            case "LaunchFlare":
            case "Shots":
            case "shots":
            case "UnderArtilleryFire":
            case "GlobalVariableValue":
            case "HealthBuff":
                return ObjectiveMapTables.AnyLocation();

            case "Skill":
            case "WeaponAssembly":
            case "TraderLoyalty":
            case "SellItemToTrader":
            case "Equipment":
            case "HealthEffect":
            case "Quest":
            case "TraderStanding":
            case "HandoverItem":
            case "handOverItem":
            case "HandOverItem":
                return ObjectiveMapTables.NoMap();

            case "HideoutArea":
                return ObjectiveMapTables.Hideout();

            case "LeaveItemAtLocation":
            case "PlaceBeacon":
                // zoneId => place-item zone table
                resolved = _tables.ResolvePlaceItemZoneId(leaf.ZoneId);
                break;

            case "CounterCreator":
                // Container type; should not normally be a leaf
                resolved = ObjectiveMapTables.Unresolved();
                break;

            default:
                resolved = ObjectiveMapTables.Unresolved();
                break;
        }

        // Sub-conditions (these appear under CounterCreator.counter.conditions[])
        if (resolved.Source == MapSource.Unresolved)
        {
            switch (type)
            {
                case "VisitPlace":
                    // target => visit zone table
                    resolved = _tables.ResolveVisitZoneId(leaf.Target);
                    break;

                case "InZone":
                    // InZone.zoneIds[] => InZone table
                    // ConditionFlattener tokenizes zoneIds into leaf.ZoneId; preserve that.
                    resolved = _tables.ResolveInZoneZoneId(leaf.ZoneId);
                    break;

                case "Kills":
					// Best-effort: attempt to resolve from the localized objective text, then fall back.
					resolved = ResolveMapFromObjectiveTextHint(leaf.ObjectiveText) ?? ObjectiveMapTables.AnyLocation();
					break;

				case "ExitName":
					// For now: Any Location (later ExitName will use exfil table)
					resolved = ObjectiveMapTables.AnyLocation();
                    break;

                case "ExitStatus":
                    // ExitStatus is often map-specific.
                    // 1) Transit objectives: treat the FIRST mentioned map as the objective map.
                    // 2) All other ExitStatus objectives: best-effort resolve from localized objective text (e.g. "Extract from Streets of Tarkov ...").
                    resolved = ResolveTransitExitStatusFromObjectiveText(leaf.ObjectiveText)
                               ?? ResolveMapFromObjectiveTextHint(leaf.ObjectiveText)
                               ?? ObjectiveMapTables.Unresolved();
                    break;

                case "Location":
                    // target contains short location name (e.g. factory4_night)
                    resolved = ResolveFromLocationIdHint(leaf.Target) ?? ObjectiveMapTables.Unresolved();
                    break;
            }
        }

        // CounterCreator Location condition inheritance (ConditionFlattener fills LocationId on sibling leaves).
        // If a leaf is still unresolved and we have a locationId hint, allow it to resolve any condition type.
        if (resolved.Source == MapSource.Unresolved)
        {
            var inherited = ResolveFromLocationIdHint(leaf.LocationId);
            if (inherited is not null)
            {
                resolved = inherited;
            }
        }

        return resolved;
    }

    private MapRefDto? ResolveFromLocationIdHint(string? locationIdOrAlias)
    {
        if (string.IsNullOrWhiteSpace(locationIdOrAlias))
        {
            return null;
        }

        var token = locationIdOrAlias.Trim();
        if (token.Length == 0)
        {
            return null;
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(token);
        if (string.IsNullOrWhiteSpace(canonical))
        {
            return null;
        }

        return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.Alias);
    }

    private MapRefDto? ResolveMapFromObjectiveTextHint(string? objectiveText)
    {
        if (string.IsNullOrWhiteSpace(objectiveText))
        {
            return null;
        }

        var text = NormalizeObjectiveText(objectiveText);
        if (text.Length == 0)
        {
            return null;
        }

        var trailing = TryResolveTrailingPreposition(text);
        if (trailing is not null)
        {
            return trailing;
        }

        return TryResolveByMentionScan(text, preferFirstMention: true);
    }

    private MapRefDto? ResolveTransitExitStatusFromObjectiveText(string? objectiveText)
    {
        if (string.IsNullOrWhiteSpace(objectiveText))
        {
            return null;
        }

        var text = NormalizeObjectiveText(objectiveText);
        if (text.Length == 0)
        {
            return null;
        }

        // Only apply this hint to transit objectives.
        if (text.IndexOf("transit", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return null;
        }

        // High-precision: trailing "... on <MapName>" / "... in <MapName>" / "... at <MapName>"
        var trailing = TryResolveTrailingPreposition(text);
        if (trailing is not null)
        {
            return trailing;
        }

        // Transit objectives often mention two maps; the FIRST mention is the objective map.
        return TryResolveByMentionScan(text, preferFirstMention: true);
    }

    private IReadOnlyDictionary<string, string> BuildMentionCandidates()
    {
        // Deterministic mention set derived from canonical identities + locale.
        // We keep this small and conservative (no fuzzy matching).
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var canonical in MapIdentityRegistry.CanonicalIdsInUiOrder)
        {
            var name = _mapLocale.GetDisplayName(canonical);
            if (!string.IsNullOrWhiteSpace(name))
            {
                d[name] = canonical;
                d[name.Replace(" ", string.Empty)] = canonical;
            }
        }

        // A few common shorthand mentions found in quest text.
        d["Streets"] = "tarkovstreets";
        d["Lab"] = "laboratory";
        d["Labs"] = "laboratory";
        d["The Lab"] = "laboratory";

        // Factory is ambiguous; prefer Day when the text is non-specific.
        d["Factory"] = "factory4_day";

        return d;
    }

    private static string NormalizeObjectiveText(string text)
    {
        // Replace non-breaking spaces and collapse whitespace.
        var normalized = text.Replace('\u00A0', ' ').Trim();
        normalized = Regex.Replace(normalized, "\\s+", " ");
        return normalized.Trim();
    }

    private MapRefDto? TryResolveTrailingPreposition(string text)
    {
        // Allow a small set of common prepositions near the end of the string.
        // Examples:
        //   "... on Woods"
        //   "... in Factory"
        //   "... at the depot on Woods" (we take the final "on Woods")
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

        // Prefer display-name mention.
        var candidates = BuildMentionCandidates();
        if (candidates.TryGetValue(candidate, out var canonicalByName) && !string.IsNullOrWhiteSpace(canonicalByName))
        {
            return new MapRefDto(Id: canonicalByName, Name: _mapLocale.GetDisplayName(canonicalByName), Source: MapSource.LocaleHint);
        }

        // Also allow canonical/id/alias tokens at the end.
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(candidate);
        if (!string.IsNullOrWhiteSpace(canonical))
        {
            return new MapRefDto(Id: canonical, Name: _mapLocale.GetDisplayName(canonical), Source: MapSource.LocaleHint);
        }

        return null;
    }

    private MapRefDto? TryResolveByMentionScan(string text, bool preferFirstMention)
    {
        var candidates = BuildMentionCandidates();
        var names = candidates.Keys;

        var found = new List<(int Index, string Name)>();
        foreach (var name in names)
        {
            // Word-ish boundary match. Works for multi-word names and avoids partial matches.
            var escaped = Regex.Escape(name);
            var match = Regex.Match(text, $"(?i)(?<!\\w){escaped}(?!\\w)");
            if (match.Success)
            {
                found.Add((match.Index, name));
            }
        }

        if (found.Count == 0)
        {
            return null;
        }

        // Choose a single mention unless we explicitly want "first mention" (transit).
        found.Sort((a, b) => a.Index.CompareTo(b.Index));
        var chosen = preferFirstMention ? found[0].Name : found[^1].Name;

        if (!preferFirstMention)
        {
            // If multiple different maps are mentioned and this is NOT transit, don't guess.
            var distinctMaps = found
                .Select(f => candidates.TryGetValue(f.Name, out var id) ? id : null)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (distinctMaps.Count != 1)
            {
                return null;
            }

            chosen = found.First(f => candidates.TryGetValue(f.Name, out var id) && string.Equals(id, distinctMaps[0], StringComparison.OrdinalIgnoreCase)).Name;
        }

        if (candidates.TryGetValue(chosen, out var mapId) && !string.IsNullOrWhiteSpace(mapId))
        {
            return new MapRefDto(Id: mapId, Name: _mapLocale.GetDisplayName(mapId), Source: MapSource.LocaleHint);
        }

        return null;
    }
}

