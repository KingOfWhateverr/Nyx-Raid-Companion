using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class SptMapExfilCatalog
{
    private readonly object _gate = new();
    private readonly LocationTable? _locationTable;
    private readonly SptLocaleCatalog? _localeCatalog;
    private readonly SptDisplayNameResolver? _displayNameResolver;
    private readonly GlobalTable? _globalTable;

    private string? _cachedLocaleCode;
    private Dictionary<string, IReadOnlyList<MapExfilDto>> _cachedByMapId = new(StringComparer.OrdinalIgnoreCase);

    public SptMapExfilCatalog(
        LocationTable locationTable,
        SptLocaleCatalog localeCatalog,
        SptDisplayNameResolver displayNameResolver,
        GlobalTable globalTable)
    {
        _locationTable = locationTable;
        _localeCatalog = localeCatalog;
        _displayNameResolver = displayNameResolver;
        _globalTable = globalTable;
    }

    internal SptMapExfilCatalog(
        LocationTable locationTable,
        SptLocaleCatalog localeCatalog,
        SptDisplayNameResolver displayNameResolver)
    {
        _locationTable = locationTable;
        _localeCatalog = localeCatalog;
        _displayNameResolver = displayNameResolver;
        _globalTable = null;
    }

    private long _cacheEpoch;
    public long CacheEpoch => System.Threading.Interlocked.Read(ref _cacheEpoch);

    public void Invalidate()
    {
        lock (_gate)
        {
            _cachedLocaleCode = null;
            _cachedByMapId = new Dictionary<string, IReadOnlyList<MapExfilDto>>(StringComparer.OrdinalIgnoreCase);
            System.Threading.Interlocked.Increment(ref _cacheEpoch);
        }
    }

    public IReadOnlyList<MapExfilDto> GetExfilsForMap(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId) || _locationTable is null)
        {
            return Array.Empty<MapExfilDto>();
        }

        var normalizedKey = mapId.Trim();
        var activeLocale = _localeCatalog?.ActiveLocaleCode ?? "en";

        lock (_gate)
        {
            if (!string.Equals(_cachedLocaleCode, activeLocale, StringComparison.OrdinalIgnoreCase))
            {
                _cachedLocaleCode = activeLocale;
                _cachedByMapId = new Dictionary<string, IReadOnlyList<MapExfilDto>>(StringComparer.OrdinalIgnoreCase);
            }
            else if (_cachedByMapId.TryGetValue(normalizedKey, out var cached))
            {
                return cached;
            }

            var location = ResolveLocation(_locationTable, normalizedKey);
            var extracted = ExtractExfils(location?.Base, _localeCatalog, _displayNameResolver, _globalTable, location?.AllExtracts);

            var locations = _locationTable.GetDictionary();
            if (locations is { Count: > 0 }
                && (_globalTable is null || _globalTable.Configuration?.RequirementReferences is not null))
            {
                _cachedByMapId[normalizedKey] = extracted;
            }

            return extracted;
        }
    }

    internal static IReadOnlyList<MapExfilDto> ExtractExfils(
        LocationBase? locationBase,
        SptLocaleCatalog? localeCatalog,
        SptDisplayNameResolver? displayNameResolver,
        GlobalTable? globalTable = null,
        IEnumerable? allExtracts = null)
    {
        if (locationBase is null)
        {
            return Array.Empty<MapExfilDto>();
        }

        var scavExitNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pmcAllExtractNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scavOnlyExtracts = new List<(string Name, string? PassageRequirement)>();
        var hasAllExtracts = false;
        if (allExtracts is not null)
        {
            foreach (var rawExtract in allExtracts)
            {
                if (rawExtract is null) continue;
                var extName = ProfileValueReader.GetString(rawExtract, "Name", "name")?.Trim();
                if (string.IsNullOrWhiteSpace(extName)) continue;
                hasAllExtracts = true;
                var side = ProfileValueReader.GetString(rawExtract, "Side", "side")?.Trim();
                var req = ProfileValueReader.GetString(rawExtract, "PassageRequirement", "passageRequirement")?.Trim();
                if (string.Equals(side, "Scav", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(side, "Coop", StringComparison.OrdinalIgnoreCase))
                {
                    scavExitNames.Add(extName);
                    if (string.Equals(side, "Scav", StringComparison.OrdinalIgnoreCase))
                    {
                        scavOnlyExtracts.Add((extName, req));
                    }
                }
                if (string.Equals(side, "Pmc", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(side, "Coop", StringComparison.OrdinalIgnoreCase))
                {
                    pmcAllExtractNames.Add(extName);
                }
            }
        }

        var secretExitNames = (locationBase.SecretExits ?? [])
            .Select(static s => s?.Name?.Trim())
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase)!;

        var combinedExits = Enumerable.Empty<Exit>();
        if (locationBase.Exits is not null)
        {
            combinedExits = combinedExits.Concat(locationBase.Exits);
        }

        if (locationBase.SecretExits is not null)
        {
            combinedExits = combinedExits.Concat(locationBase.SecretExits);
        }

        var byExitName = new Dictionary<string, MapExfilDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var exit in combinedExits)
        {
            if (exit is null || string.IsNullOrWhiteSpace(exit.Name))
            {
                continue;
            }

            var rawName = exit.Name;
            var exitName = rawName.Trim();
            var displayName = TryResolveLocaleString(localeCatalog, rawName) ?? exitName;
            var passageRequirement = exit.PassageRequirement.ToString();
            var isNoneRequirement = IsNoneRequirement(passageRequirement);

            string? requiredItemTpl = null;
            string? requiredItemLabel = null;
            int? requiredItemCount = null;

            if (!isNoneRequirement && IsItemRequirement(passageRequirement))
            {
                requiredItemTpl = string.IsNullOrWhiteSpace(exit.Id) ? null : exit.Id.Trim();
                requiredItemLabel = !string.IsNullOrWhiteSpace(requiredItemTpl)
                    ? displayNameResolver?.ItemNameOrTpl(requiredItemTpl)
                    : null;

                var rawCount = exit.Count is > 0 ? exit.Count : exit.CountPVE;
                if (rawCount is > 0)
                {
                    requiredItemCount = rawCount;
                }
                else if (requiredItemTpl is not null)
                {
                    requiredItemCount = 1;
                }
            }

            var requiredSlot = !isNoneRequirement && IsSlotRequirement(passageRequirement)
                ? exit.RequiredSlot?.ToString()
                : null;
            var requirementTip = NormalizeRequirementTip(
                exit.RequirementTip,
                passageRequirement,
                requiredItemLabel,
                localeCatalog);
            var eligibleForPmc = exit.EligibleForPMC;

            MapExfilDto candidate;
            if (string.Equals(passageRequirement, "Reference", StringComparison.OrdinalIgnoreCase)
                && TryExpandReferenceExit(
                    exit,
                    exitName,
                    displayName,
                    requirementTip,
                    eligibleForPmc,
                    localeCatalog,
                    displayNameResolver,
                    globalTable,
                    out var expandedReference))
            {
                candidate = expandedReference;
            }
            else
            {
                candidate = new MapExfilDto(
                    ExitName: exitName,
                    DisplayName: displayName,
                    PassageRequirement: passageRequirement,
                    RequiredItemTpl: requiredItemTpl,
                    RequiredItemLabel: requiredItemLabel,
                    RequiredItemCount: requiredItemCount,
                    RequiredSlot: requiredSlot,
                    RequirementTip: requirementTip,
                    EligibleForPmc: eligibleForPmc);
            }

            var isCoopExit = string.Equals(passageRequirement, "ScavCooperation", StringComparison.OrdinalIgnoreCase);
            var isPaidVex = string.Equals(passageRequirement, "TransferItem", StringComparison.OrdinalIgnoreCase);
            var isSecretExit = secretExitNames.Contains(exitName);
            bool? eligibleForScav = isCoopExit
                ? true
                : isPaidVex || isSecretExit
                    ? false
                    : hasAllExtracts
                        ? scavExitNames.Contains(exitName)
                        : exitName.Contains("_scav_", StringComparison.OrdinalIgnoreCase)
                            ? true
                            : exitName.Contains("_pmc_", StringComparison.OrdinalIgnoreCase)
                                ? false
                                : null;

            candidate = candidate with { EligibleForScav = eligibleForScav };

            byExitName[exitName] = byExitName.TryGetValue(exitName, out var existing)
                ? MergeExitRequirements(existing, candidate)
                : candidate;
        }

        foreach (var (scavExitName, scavPassageReq) in scavOnlyExtracts)
        {
            if (byExitName.ContainsKey(scavExitName))
            {
                continue;
            }

            var displayName = TryResolveLocaleString(localeCatalog, scavExitName) ?? scavExitName;
            var passageReq = string.IsNullOrWhiteSpace(scavPassageReq) ? "None" : scavPassageReq;
            var eligibleForPmc = pmcAllExtractNames.Contains(scavExitName);
            byExitName[scavExitName] = new MapExfilDto(
                ExitName: scavExitName,
                DisplayName: displayName,
                PassageRequirement: passageReq,
                EligibleForPmc: eligibleForPmc,
                EligibleForScav: true);
        }

        foreach (var transit in locationBase.Transits ?? [])
        {
            if (transit?.IsActive != true) continue;
            var target = MapIdentityRegistry.TryResolveCanonicalId(transit.Location)
                ?? MapIdentityRegistry.TryResolveCanonicalId(transit.Target);
            if (target is null)
            {
                continue;
            }

            var targetName = TryResolveLocaleString(localeCatalog, MapIdentityRegistry.TryGetLocaleKey(target) ?? target)
                ?? (EnglishFallbacks.TryGetMapName(target, out var english) ? english : target);
            var name = transit.Name?.Trim();
            var label = TryResolveLocaleString(localeCatalog, transit.Description)
                ?? TryResolveLocaleString(localeCatalog, name)
                ?? $"Transit to {targetName}";
            var key = string.IsNullOrEmpty(name) ? $"transit-{transit.Id}-{target}" : name;
            byExitName.TryAdd(key, new MapExfilDto(key, label, "None", EligibleForPmc: true,
                IsTransit: true, TargetMapId: target, TargetMapName: targetName, EligibleForScav: true));
        }

        if (byExitName.Count == 0)
        {
            return Array.Empty<MapExfilDto>();
        }

        return byExitName.Values
            .OrderBy(static exfil => IsNoneRequirement(exfil.PassageRequirement) ? 1 : 0)
            .ThenBy(static exfil => exfil.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static exfil => exfil.ExitName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static Location? ResolveLocation(LocationTable locationTable, string mapId)
    {
        var trimmed = mapId.Trim();
        var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(trimmed) ?? trimmed;

        var candidates = new List<string>(4);
        if (trimmed.ToLowerInvariant() is "sandbox_start" or "laboratory_dark")
        {
            AddCandidate(candidates, resolvedMapId);
        }
        AddCandidate(candidates, trimmed);
        AddCandidate(candidates, resolvedMapId);
        if (string.Equals(resolvedMapId, "sandbox", StringComparison.OrdinalIgnoreCase))
        {
            AddCandidate(candidates, "sandbox_high");
        }
        else if (string.Equals(resolvedMapId, "factory4_day", StringComparison.OrdinalIgnoreCase))
        {
            AddCandidate(candidates, "factory4_night");
        }

        var locations = locationTable.GetDictionary();
        Location? fallbackLocation = null;

        foreach (var candidate in candidates)
        {
            var location = TryFindLocation(locationTable, locations, candidate);
            if (location?.Base is null)
            {
                continue;
            }

            if (HasAnyExits(location.Base))
            {
                return location;
            }

            fallbackLocation ??= location;
        }

        return fallbackLocation;
    }

    private static Location? TryFindLocation(
        LocationTable locationTable,
        IReadOnlyDictionary<string, Location>? locations,
        string candidate)
    {
        var mappedKey = locationTable.GetMappedKey(candidate.ToLowerInvariant());

        if (locations is not null)
        {
            foreach (var (key, location) in locations)
            {
                if (location?.Base is null)
                {
                    continue;
                }

                if (string.Equals(key, candidate, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, mappedKey, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(location.Base.Id?.Trim(), candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return location;
                }
            }
        }

        return locationTable.GetLocation(candidate);
    }

    private static void AddCandidate(List<string> candidates, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)
            && !candidates.Contains(value, StringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(value);
        }
    }

    private static bool HasAnyExits(LocationBase locationBase)
        => locationBase.Transits?.Any() == true
           || (locationBase.Exits is not null && locationBase.Exits.Any())
           || (locationBase.SecretExits is not null && locationBase.SecretExits.Count > 0);

    private static string? TryResolveLocaleString(SptLocaleCatalog? localeCatalog, string? rawValue)
    {
        if (localeCatalog is null || string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var trimmed = rawValue.Trim();
        if (localeCatalog.TryGetGlobalLocaleValue(trimmed, out var localized)
            && !string.IsNullOrWhiteSpace(localized))
        {
            return localized.Trim();
        }

        if (!string.Equals(rawValue, trimmed, StringComparison.Ordinal)
            && localeCatalog.TryGetGlobalLocaleValue(rawValue, out localized)
            && !string.IsNullOrWhiteSpace(localized))
        {
            return localized.Trim();
        }

        if (localeCatalog.TryGetGlobalLocaleValue($"{trimmed}_PMC", out localized)
            && !string.IsNullOrWhiteSpace(localized))
        {
            return localized.Trim();
        }

        // BSG ships Interchange's secret exit as "interchange_secret_extraction_quest" (and
        // "interchange_secret_extraction" on Icebreaker) while the locale entry is keyed under
        // "ex_interchange_secret_basement" ("Smugglers' Tunnel").
        if ((trimmed.Equals("interchange_secret_extraction_quest", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("interchange_secret_extraction", StringComparison.OrdinalIgnoreCase))
            && localeCatalog.TryGetGlobalLocaleValue("ex_interchange_secret_basement", out localized)
            && !string.IsNullOrWhiteSpace(localized))
        {
            return localized.Trim();
        }

        return null;
    }

    private static string? NormalizeRequirementTip(
        string? rawTip,
        string? passageRequirement,
        string? requiredItemLabel,
        SptLocaleCatalog? localeCatalog)
    {
        if (string.IsNullOrWhiteSpace(rawTip))
        {
            return null;
        }

        var trimmed = rawTip.Trim();
        if (trimmed.Equals("TIP IS HARDCODED", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (IsNoneRequirement(passageRequirement)
            && trimmed.Equals("Free Exit", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!string.Equals(passageRequirement, "ScavCooperation", StringComparison.OrdinalIgnoreCase)
            && (trimmed.Equals("EXFIL_Cooperate", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("EXFIL_Cooperate_PMC", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var resolved = TryResolveLocaleString(localeCatalog, trimmed) ?? trimmed;
        if (resolved.Contains("{0}", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(requiredItemLabel))
            {
                return null;
            }

            resolved = resolved.Replace("{0}", requiredItemLabel, StringComparison.Ordinal);
        }

        return resolved;
    }

    private static MapExfilDto MergeExitRequirements(MapExfilDto existing, MapExfilDto candidate)
    {
        var primary = existing;
        var secondary = candidate;
        if (GetRequirementPriority(candidate.PassageRequirement) > GetRequirementPriority(existing.PassageRequirement))
        {
            (primary, secondary) = (candidate, existing);
        }

        var sameItem = primary.RequiredItemTpl is null
            || string.Equals(primary.RequiredItemTpl, secondary.RequiredItemTpl, StringComparison.OrdinalIgnoreCase);
        var requirements = (existing.Requirements ?? [AsRequirement(existing)])
            .Concat(candidate.Requirements ?? [AsRequirement(candidate)])
            .Where(static requirement => !IsNoneRequirement(requirement.PassageRequirement)
                || requirement.RequiredSlot is not null || requirement.RequirementTip is not null)
            .Distinct()
            .ToArray();
        return primary with
        {
            RequiredItemTpl = primary.RequiredItemTpl ?? secondary.RequiredItemTpl,
            RequiredItemLabel = primary.RequiredItemLabel ?? (sameItem ? secondary.RequiredItemLabel : null),
            RequiredItemCount = primary.RequiredItemCount ?? (sameItem ? secondary.RequiredItemCount : null),
            RequiredSlot = primary.RequiredSlot ?? secondary.RequiredSlot,
            RequirementTip = primary.RequirementTip ?? secondary.RequirementTip,
            EligibleForPmc = secondary.EligibleForPmc == true ? true : primary.EligibleForPmc ?? secondary.EligibleForPmc,
            EligibleForScav = secondary.EligibleForScav == true ? true : primary.EligibleForScav ?? secondary.EligibleForScav,
            Requirements = requirements.Length > 1 ? requirements : null,
        };
    }

    private static bool TryExpandReferenceExit(
        Exit exit,
        string exitName,
        string displayName,
        string? outerRequirementTip,
        bool? eligibleForPmc,
        SptLocaleCatalog? localeCatalog,
        SptDisplayNameResolver? displayNameResolver,
        GlobalTable? globalTable,
        out MapExfilDto expanded)
    {
        expanded = default!;
        var referenceId = exit.Id?.Trim();
        if (string.IsNullOrWhiteSpace(referenceId)
            || globalTable?.Configuration?.RequirementReferences is not { } references)
        {
            return false;
        }

        var candidates = new List<MapExfilDto>(4);
        var matchedKnownReference = false;

        void AddReferenceEntry(
            string? rawRequirement,
            string? rawId,
            double? rawCount,
            string? rawRequiredSlot,
            string? rawTip)
        {
            var reqType = rawRequirement?.Trim();
            if (string.IsNullOrWhiteSpace(reqType))
            {
                return;
            }

            var isNone = IsNoneRequirement(reqType);
            string? itemTpl = null;
            string? itemLabel = null;
            int? itemCount = null;

            if (!isNone && IsItemRequirement(reqType))
            {
                itemTpl = string.IsNullOrWhiteSpace(rawId) ? null : rawId.Trim();
                itemLabel = !string.IsNullOrWhiteSpace(itemTpl)
                    ? displayNameResolver?.ItemNameOrTpl(itemTpl)
                    : null;

                if (rawCount is > 0d && double.IsFinite(rawCount.Value))
                {
                    itemCount = Math.Max(1, (int)Math.Round(rawCount.Value, MidpointRounding.AwayFromZero));
                }
                else if (itemTpl is not null)
                {
                    itemCount = 1;
                }
            }

            var slot = !isNone && IsSlotRequirement(reqType) && !string.IsNullOrWhiteSpace(rawRequiredSlot)
                ? rawRequiredSlot.Trim()
                : null;
            var tip = NormalizeRequirementTip(rawTip, reqType, itemLabel, localeCatalog);

            candidates.Add(new MapExfilDto(
                ExitName: exitName,
                DisplayName: displayName,
                PassageRequirement: reqType,
                RequiredItemTpl: itemTpl,
                RequiredItemLabel: itemLabel,
                RequiredItemCount: itemCount,
                RequiredSlot: slot,
                RequirementTip: tip,
                EligibleForPmc: eligibleForPmc));
        }

        if ((string.Equals(referenceId, "Alpinist", StringComparison.OrdinalIgnoreCase)
             || string.Equals(referenceId, "Alpinists", StringComparison.OrdinalIgnoreCase))
            && references.Alpinists is not null)
        {
            matchedKnownReference = true;
            foreach (var entry in references.Alpinists)
            {
                if (entry is null)
                {
                    continue;
                }

                AddReferenceEntry(entry.Requirement, entry.Id, entry.Count, entry.RequiredSlot, entry.RequirementTip);
            }
        }
        else if (references.ExtensionData is { Count: > 0 })
        {
            foreach (var (extKey, extValue) in references.ExtensionData)
            {
                if (!string.Equals(extKey?.Trim(), referenceId, StringComparison.OrdinalIgnoreCase) || extValue is null)
                {
                    continue;
                }

                if (extValue is JsonElement jsonEl && jsonEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var itemEl in jsonEl.EnumerateArray())
                    {
                        if (itemEl.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        AddReferenceEntry(
                            ProfileValueReader.GetString(itemEl, "Requirement", "requirement"),
                            ProfileValueReader.GetString(itemEl, "Id", "id"),
                            ProfileValueReader.GetInt(itemEl, "Count", "count"),
                            ProfileValueReader.GetString(itemEl, "RequiredSlot", "requiredSlot"),
                            ProfileValueReader.GetString(itemEl, "RequirementTip", "requirementTip"));
                    }
                }
                else if (extValue is IEnumerable list && extValue is not string)
                {
                    foreach (var entry in list)
                    {
                        if (entry is null)
                        {
                            continue;
                        }

                        AddReferenceEntry(
                            ProfileValueReader.GetString(entry, "Requirement", "requirement"),
                            ProfileValueReader.GetString(entry, "Id", "id"),
                            ProfileValueReader.TryGetDouble(entry, "Count", "count"),
                            ProfileValueReader.GetString(entry, "RequiredSlot", "requiredSlot"),
                            ProfileValueReader.GetString(entry, "RequirementTip", "requirementTip"));
                    }
                }

                break;
            }
        }

        if (candidates.Count == 0)
        {
            if (matchedKnownReference)
            {
                expanded = new MapExfilDto(
                    ExitName: exitName,
                    DisplayName: displayName,
                    PassageRequirement: "None",
                    RequiredItemTpl: null,
                    RequiredItemLabel: null,
                    RequiredItemCount: null,
                    RequiredSlot: null,
                    RequirementTip: null,
                    EligibleForPmc: eligibleForPmc);
                return true;
            }

            return false;
        }

        var merged = candidates[0];
        for (var i = 1; i < candidates.Count; i++)
        {
            merged = MergeExitRequirements(merged, candidates[i]);
        }

        expanded = merged with
        {
            RequirementTip = merged.RequirementTip ?? outerRequirementTip,
            Requirements = merged.Requirements ?? [AsRequirement(merged)],
        };
        return true;
    }

    private static MapExfilRequirementDto AsRequirement(MapExfilDto exfil)
        => new(exfil.PassageRequirement, exfil.RequiredItemTpl, exfil.RequiredItemLabel, exfil.RequiredItemCount,
            exfil.RequiredSlot, exfil.RequirementTip);

    private static bool IsItemRequirement(string? passageRequirement)
        => string.Equals(passageRequirement, "TransferItem", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "SecretTransferItem", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "HasItem", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "WearsItem", StringComparison.OrdinalIgnoreCase);

    private static bool IsSlotRequirement(string? passageRequirement)
        => string.Equals(passageRequirement, "Empty", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "NotEmpty", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "WearsItem", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "EmptyOrSize", StringComparison.OrdinalIgnoreCase)
           || string.Equals(passageRequirement, "RequiredSlot", StringComparison.OrdinalIgnoreCase);

    private static int GetRequirementPriority(string? passageRequirement)
    {
        if (string.Equals(passageRequirement, "TransferItem", StringComparison.OrdinalIgnoreCase)
            || string.Equals(passageRequirement, "SecretTransferItem", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        if (string.Equals(passageRequirement, "HasItem", StringComparison.OrdinalIgnoreCase)
            || string.Equals(passageRequirement, "WearsItem", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return IsNoneRequirement(passageRequirement) ? 0 : 1;
    }

    private static bool IsNoneRequirement(string? passageRequirement)
        => string.IsNullOrWhiteSpace(passageRequirement)
           || string.Equals(passageRequirement, "None", StringComparison.OrdinalIgnoreCase);
}
