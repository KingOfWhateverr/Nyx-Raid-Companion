using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Localization;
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

    private string? _cachedLocaleCode;
    private Dictionary<string, IReadOnlyList<MapExfilDto>> _cachedByMapId = new(StringComparer.OrdinalIgnoreCase);

    public SptMapExfilCatalog(
        LocationTable locationTable,
        SptLocaleCatalog localeCatalog,
        SptDisplayNameResolver displayNameResolver)
    {
        _locationTable = locationTable;
        _localeCatalog = localeCatalog;
        _displayNameResolver = displayNameResolver;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _cachedLocaleCode = null;
            _cachedByMapId = new Dictionary<string, IReadOnlyList<MapExfilDto>>(StringComparer.OrdinalIgnoreCase);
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

            var locationBase = ResolveLocationBase(_locationTable, normalizedKey);
            var extracted = ExtractExfils(locationBase, _localeCatalog, _displayNameResolver);

            var locations = _locationTable.GetDictionary();
            if (locations is { Count: > 0 })
            {
                _cachedByMapId[normalizedKey] = extracted;
            }

            return extracted;
        }
    }

    internal static IReadOnlyList<MapExfilDto> ExtractExfils(
        LocationBase? locationBase,
        SptLocaleCatalog? localeCatalog,
        SptDisplayNameResolver? displayNameResolver)
    {
        if (locationBase is null)
        {
            return Array.Empty<MapExfilDto>();
        }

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

                var rawCount = exit.CountPVE is > 0 ? exit.CountPVE : exit.Count;
                if (rawCount is > 0)
                {
                    requiredItemCount = rawCount;
                }
                else if (requiredItemTpl is not null)
                {
                    requiredItemCount = 1;
                }
            }

            var requiredSlot = isNoneRequirement ? null : exit.RequiredSlot?.ToString();
            var requirementTip = string.IsNullOrWhiteSpace(exit.RequirementTip)
                ? null
                : (TryResolveLocaleString(localeCatalog, exit.RequirementTip) ?? exit.RequirementTip.Trim());
            var eligibleForPmc = exit.EligibleForPMC;

            var candidate = new MapExfilDto(
                ExitName: exitName,
                DisplayName: displayName,
                PassageRequirement: passageRequirement,
                RequiredItemTpl: requiredItemTpl,
                RequiredItemLabel: requiredItemLabel,
                RequiredItemCount: requiredItemCount,
                RequiredSlot: requiredSlot,
                RequirementTip: requirementTip,
                EligibleForPmc: eligibleForPmc);

            byExitName[exitName] = byExitName.TryGetValue(exitName, out var existing)
                ? MergeExitRequirements(existing, candidate)
                : candidate;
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

    private static LocationBase? ResolveLocationBase(LocationTable locationTable, string mapId)
    {
        var trimmed = mapId.Trim();
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(trimmed) ?? trimmed;

        var candidates = new List<string>(4) { trimmed };
        AddCandidate(candidates, canonical);
        if (string.Equals(canonical, "sandbox", StringComparison.OrdinalIgnoreCase))
        {
            AddCandidate(candidates, "sandbox_high");
        }
        else if (string.Equals(canonical, "factory4_day", StringComparison.OrdinalIgnoreCase))
        {
            AddCandidate(candidates, "factory4_night");
        }

        var locations = locationTable.GetDictionary();
        LocationBase? fallbackBase = null;

        foreach (var candidate in candidates)
        {
            var locationBase = TryFindLocationBase(locationTable, locations, candidate);
            if (locationBase is null)
            {
                continue;
            }

            if (HasAnyExits(locationBase))
            {
                return locationBase;
            }

            fallbackBase ??= locationBase;
        }

        return fallbackBase;
    }

    private static LocationBase? TryFindLocationBase(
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
                    return location.Base;
                }
            }
        }

        return locationTable.GetLocation(candidate)?.Base;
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
        => (locationBase.Exits is not null && locationBase.Exits.Any())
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

        return null;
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
            .Append(AsRequirement(candidate))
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
            Requirements = requirements.Length > 1 ? requirements : null,
        };
    }

    private static MapExfilRequirementDto AsRequirement(MapExfilDto exfil)
        => new(exfil.PassageRequirement, exfil.RequiredItemTpl, exfil.RequiredItemLabel, exfil.RequiredItemCount,
            exfil.RequiredSlot, exfil.RequirementTip);

    private static bool IsItemRequirement(string? passageRequirement)
        => passageRequirement is "TransferItem" or "SecretTransferItem" or "HasItem" or "WearsItem";

    private static int GetRequirementPriority(string? passageRequirement)
    {
        return passageRequirement switch
        {
            "TransferItem" or "SecretTransferItem" => 3,
            "HasItem" or "WearsItem" => 2,
            _ => IsNoneRequirement(passageRequirement) ? 0 : 1,
        };
    }

    private static bool IsNoneRequirement(string? passageRequirement)
        => string.IsNullOrWhiteSpace(passageRequirement)
           || string.Equals(passageRequirement, "None", StringComparison.OrdinalIgnoreCase);
}
