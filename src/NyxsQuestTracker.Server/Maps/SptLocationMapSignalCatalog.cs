using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class SptLocationMapSignalCatalog
{
    internal static readonly IReadOnlySet<string> NonPlayableLocationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "develop",
        "hideout",
        "privatearea",
        "suburbs",
        "terminal",
        "town"
    };

    private static readonly IReadOnlySet<string> s_ignoredGenericBotRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "assault",
        "cursedAssault",
        "marksman",
        "savage",
        "pmcBEAR",
        "pmcUSEC",
        "gifter",
        "arenaFighterEvent",
        "crazyAssaultEvent",
        "peacemaker"
    };

    private readonly object _gate = new();
    private readonly LocationTable? _locationTable;
    private readonly Func<string?, bool> _isQuestItemTpl;
    private SignalSnapshot? _snapshot;

    public SptLocationMapSignalCatalog(
        LocationTable locationTable,
        SptDisplayNameResolver displayNameResolver)
    {
        _locationTable = locationTable;
        _isQuestItemTpl = displayNameResolver.IsQuestItemTpl;
    }

    private SptLocationMapSignalCatalog(SignalSnapshot snapshot)
    {
        _snapshot = snapshot;
        _isQuestItemTpl = static _ => false;
    }

    internal static SptLocationMapSignalCatalog CreateForTests(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? extractToMaps = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? bossRoleToMaps = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? questItemTplToMaps = null)
    {
        return new SptLocationMapSignalCatalog(new SignalSnapshot(
            NormalizeSignalDictionary(extractToMaps),
            NormalizeSignalDictionary(bossRoleToMaps),
            NormalizeSignalDictionary(questItemTplToMaps)));
    }

    internal static SptLocationMapSignalCatalog CreateFromLocationTableForTests(
        LocationTable locationTable,
        Func<string?, bool>? isQuestItemTpl = null)
    {
        var snapshot = BuildSnapshot(locationTable, isQuestItemTpl ?? (static _ => false));
        return new SptLocationMapSignalCatalog(snapshot);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> ExtractToMaps => EnsureBuilt().ExtractToMaps;

    public IReadOnlyDictionary<string, IReadOnlyList<string>> BossRoleToMaps => EnsureBuilt().BossRoleToMaps;

    public IReadOnlyDictionary<string, IReadOnlyList<string>> QuestItemTplToMaps => EnsureBuilt().QuestItemTplToMaps;

    public bool TryGetMapsForExtract(string? extractName, out IReadOnlyList<string> mapIds)
        => TryLookup(EnsureBuilt().ExtractToMaps, extractName, out mapIds);

    public bool TryGetMapsForBossRole(string? role, out IReadOnlyList<string> mapIds)
        => TryLookup(EnsureBuilt().BossRoleToMaps, role, out mapIds);

    public bool TryGetMapsForQuestItemTpl(string? itemTpl, out IReadOnlyList<string> mapIds)
        => TryLookup(EnsureBuilt().QuestItemTplToMaps, itemTpl, out mapIds);

    private static bool TryLookup(
        IReadOnlyDictionary<string, IReadOnlyList<string>> table,
        string? rawKey,
        out IReadOnlyList<string> mapIds)
    {
        var key = rawKey?.Trim();
        if (!string.IsNullOrWhiteSpace(key) && table.TryGetValue(key, out var found) && found.Count > 0)
        {
            mapIds = found;
            return true;
        }

        mapIds = Array.Empty<string>();
        return false;
    }

    private SignalSnapshot EnsureBuilt()
    {
        var current = System.Threading.Volatile.Read(ref _snapshot);
        if (current is not null)
        {
            return current;
        }

        lock (_gate)
        {
            if (_snapshot is not null)
            {
                return _snapshot;
            }

            if (_locationTable is null)
            {
                return SignalSnapshot.Empty;
            }

            var locations = _locationTable.GetDictionary();
            if (locations is null || locations.Count == 0)
            {
                return SignalSnapshot.Empty;
            }

            var built = BuildSnapshot(_locationTable, _isQuestItemTpl);
            _snapshot = built;
            return built;
        }
    }

    internal static SignalSnapshot BuildSnapshot(LocationTable locationTable, Func<string?, bool> isQuestItemTpl)
    {
        var extractSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var bossSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var itemSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var locations = locationTable.GetDictionary();
        if (locations is null || locations.Count == 0)
        {
            return SignalSnapshot.Empty;
        }

        foreach (var (locationKey, location) in locations)
        {
            if (location is null || NonPlayableLocationIds.Contains(locationKey))
            {
                continue;
            }

            var rawId = !string.IsNullOrWhiteSpace(location.Base?.Id) ? location.Base.Id : locationKey;
            if (NonPlayableLocationIds.Contains(rawId))
            {
                continue;
            }

            var canonicalMapId = MapIdentityRegistry.TryResolveCanonicalId(rawId)
                ?? MapIdentityRegistry.TryResolveCanonicalId(locationKey);
            if (string.IsNullOrWhiteSpace(canonicalMapId) || NonPlayableLocationIds.Contains(canonicalMapId))
            {
                continue;
            }

            CollectExtractSignals(location, canonicalMapId, extractSets);
            CollectBossSignals(location, canonicalMapId, bossSets);
            CollectLooseLootQuestItemSignals(location, canonicalMapId, isQuestItemTpl, itemSets);
        }

        return new SignalSnapshot(
            FreezeSets(extractSets),
            FreezeSets(bossSets),
            FreezeSets(itemSets));
    }

    private static void CollectExtractSignals(
        Location location,
        string canonicalMapId,
        Dictionary<string, HashSet<string>> extractSets)
    {
        if (location.Base?.Exits is not null)
        {
            foreach (var exit in location.Base.Exits)
            {
                AddSignal(extractSets, exit?.Name, canonicalMapId);
            }
        }

        if (location.Base?.SecretExits is not null)
        {
            foreach (var secretExit in location.Base.SecretExits)
            {
                AddSignal(extractSets, secretExit?.Name, canonicalMapId);
            }
        }

        if (location.AllExtracts is not null)
        {
            foreach (var extract in location.AllExtracts)
            {
                AddSignal(extractSets, extract?.Name, canonicalMapId);
            }
        }
    }

    private static void CollectBossSignals(
        Location location,
        string canonicalMapId,
        Dictionary<string, HashSet<string>> bossSets)
    {
        var spawns = location.Base?.BossLocationSpawn;
        if (spawns is null)
        {
            return;
        }

        foreach (var spawn in spawns)
        {
            if (spawn is null || spawn.BossChance is <= 0)
            {
                continue;
            }

            var bossName = spawn.BossName?.Trim();
            if (!string.IsNullOrWhiteSpace(bossName) && !s_ignoredGenericBotRoles.Contains(bossName))
            {
                AddSignal(bossSets, bossName, canonicalMapId);
            }

            var escortType = spawn.BossEscortType?.Trim();
            if (ShouldIncludeEscortRole(bossName, escortType, spawn.BossEscortAmount))
            {
                AddSignal(bossSets, escortType, canonicalMapId);
            }

            if (spawn.Supports is null)
            {
                continue;
            }

            foreach (var support in spawn.Supports)
            {
                var supportRole = support?.BossEscortType?.Trim();
                if (ShouldIncludeEscortRole(bossName, supportRole, support?.BossEscortAmount))
                {
                    AddSignal(bossSets, supportRole, canonicalMapId);
                }
            }
        }
    }

    private static bool ShouldIncludeEscortRole(string? bossName, string? role, string? amountText)
    {
        if (string.IsNullOrWhiteSpace(role) || s_ignoredGenericBotRoles.Contains(role))
        {
            return false;
        }

        // BSG lists exUsec escorts on Goons in bigmap/woods; real Rogues spawn via BossName == "exUsec" on Lighthouse.
        if (string.Equals(bossName, "bossKnight", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(role, "exUsec", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return HasPositiveEscortAmount(amountText);
    }

    private static bool HasPositiveEscortAmount(string? amountText)
    {
        if (string.IsNullOrWhiteSpace(amountText))
        {
            return false;
        }

        var parts = amountText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectLooseLootQuestItemSignals(
        Location location,
        string canonicalMapId,
        Func<string?, bool> isQuestItemTpl,
        Dictionary<string, HashSet<string>> itemSets)
    {
        LooseLoot? looseLoot;
        try
        {
            looseLoot = location.LooseLoot?.Value;
        }
        catch
        {
            return;
        }

        if (looseLoot is null)
        {
            return;
        }

        ScanSpawnpoints(looseLoot.Spawnpoints, canonicalMapId, isQuestItemTpl, itemSets);
        ScanSpawnpoints(looseLoot.SpawnpointsForced, canonicalMapId, isQuestItemTpl, itemSets);
    }

    private static void ScanSpawnpoints(
        IEnumerable<Spawnpoint>? spawnpoints,
        string canonicalMapId,
        Func<string?, bool> isQuestItemTpl,
        Dictionary<string, HashSet<string>> itemSets)
    {
        if (spawnpoints is null)
        {
            return;
        }

        foreach (var spawnpoint in spawnpoints)
        {
            var items = spawnpoint?.Template?.Items;
            if (items is null)
            {
                continue;
            }

            foreach (var item in items)
            {
                if (item is null)
                {
                    continue;
                }

                var tpl = item.Template.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(tpl) || !isQuestItemTpl(tpl))
                {
                    continue;
                }

                AddSignal(itemSets, tpl, canonicalMapId);
            }
        }
    }

    private static void AddSignal(
        Dictionary<string, HashSet<string>> sets,
        string? rawKey,
        string canonicalMapId)
    {
        var key = rawKey?.Trim();
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (!sets.TryGetValue(key, out var maps))
        {
            maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            sets[key] = maps;
        }

        maps.Add(canonicalMapId);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> FreezeSets(
        Dictionary<string, HashSet<string>> sets)
    {
        var frozen = new Dictionary<string, IReadOnlyList<string>>(sets.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, maps) in sets)
        {
            frozen[key] = SortCanonicalMaps(maps);
        }

        return frozen;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> NormalizeSignalDictionary(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? source)
    {
        var frozen = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return frozen;
        }

        foreach (var (rawKey, rawMaps) in source)
        {
            var key = rawKey?.Trim();
            if (string.IsNullOrWhiteSpace(key) || rawMaps is null || rawMaps.Count == 0)
            {
                continue;
            }

            var canonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawMap in rawMaps)
            {
                if (!string.IsNullOrWhiteSpace(rawMap))
                {
                    var resolved = MapIdentityRegistry.TryResolveCanonicalId(rawMap.Trim());
                    if (!string.IsNullOrWhiteSpace(resolved) && !NonPlayableLocationIds.Contains(resolved))
                    {
                        canonical.Add(resolved);
                    }
                }
            }

            if (canonical.Count > 0)
            {
                frozen[key] = SortCanonicalMaps(canonical);
            }
        }

        return frozen;
    }

    private static IReadOnlyList<string> SortCanonicalMaps(IEnumerable<string> mapIds)
    {
        return mapIds
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(MapIdentityRegistry.GetUiOrderIndex)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal sealed record SignalSnapshot(
        IReadOnlyDictionary<string, IReadOnlyList<string>> ExtractToMaps,
        IReadOnlyDictionary<string, IReadOnlyList<string>> BossRoleToMaps,
        IReadOnlyDictionary<string, IReadOnlyList<string>> QuestItemTplToMaps)
    {
        public static SignalSnapshot Empty { get; } = new(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
    }
}
