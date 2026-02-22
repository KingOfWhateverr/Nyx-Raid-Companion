using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Loads and caches extract (exit) names from the disk-backed extract catalog.
/// </summary>
/// <remarks>
/// This is used to infer a map for ExitStatus objectives when paired with an ExitName condition.
/// </remarks>
[Injectable]
public sealed class SptLocationDbExtractCatalogProvider
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly ExtractCatalogFileService _extractCatalogFile;
    private readonly QuestZoneCatalogFileService _questZoneCatalogFile;

    private readonly object _gate = new();
    private bool _attemptedLoad;
    private ExtractCatalog? _cached;

    /// <summary>Creates the extract (exit) catalog provider.</summary>
    /// <param name="logger">SPT logger.</param>
    public SptLocationDbExtractCatalogProvider(
        ISptLogger<NyxsQuestTrackerMod> logger,
        ExtractCatalogFileService extractCatalogFile,
        QuestZoneCatalogFileService questZoneCatalogFile)
    {
        _logger = logger;
        _extractCatalogFile = extractCatalogFile;
        _questZoneCatalogFile = questZoneCatalogFile;
    }

    /// <summary>Gets the cached extract catalog, loading it from disk on first use.</summary>
    public ExtractCatalog? GetOrLoad()
    {
        lock (_gate)
        {
            if (_attemptedLoad)
            {
                return _cached;
            }

            _cached = TryLoad();
            _attemptedLoad = true;
            return _cached;
        }
    }

    /// <summary>Clears the cached catalog so it will be reloaded on next access.</summary>
    public void ClearCache()
    {
        lock (_gate)
        {
            _attemptedLoad = false;
            _cached = null;
        }
    }

    private ExtractCatalog? TryLoad()
    {
        try
        {
            _extractCatalogFile.LoadOrCreate();
            var snapshot = _extractCatalogFile.GetSnapshot();

            var exitToMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ambiguous = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var (mapId, map) in snapshot.Maps)
            {
                var canonicalMapId = MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
                if (map?.Extracts is null)
                {
                    continue;
                }

                foreach (var exitNameRaw in map.Extracts)
                {
                    if (string.IsNullOrWhiteSpace(exitNameRaw))
                    {
                        continue;
                    }

                    var exitName = exitNameRaw.Trim();

                    // Keep quest-zone runtime catalog in sync with map extract catalog.
                    _questZoneCatalogFile.EnsureMappedZone(canonicalMapId, exitName, "exit");

                    if (ambiguous.TryGetValue(exitName, out var set))
                    {
                        set.Add(canonicalMapId);
                        continue;
                    }

                    if (exitToMap.TryGetValue(exitName, out var existing))
                    {
                        if (!string.Equals(existing, canonicalMapId, StringComparison.OrdinalIgnoreCase))
                        {
                            exitToMap.Remove(exitName);
                            ambiguous[exitName] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { existing, canonicalMapId };
                        }

                        continue;
                    }

                    exitToMap[exitName] = canonicalMapId;
                }
            }

            return new ExtractCatalog(exitToMap, ambiguous.ToDictionary(k => k.Key, v => (IReadOnlyList<string>)v.Value.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Failed to load extract catalog: {ex}");
            return null;
        }
    }

    /// <summary>Resolved and ambiguous extract name mappings.</summary>
    /// <param name="ExitNameToMapId">Unambiguous exit name to map id mapping.</param>
    /// <param name="AmbiguousExitNames">Exit names that appear on multiple maps.</param>
    public sealed record ExtractCatalog(
        IReadOnlyDictionary<string, string> ExitNameToMapId,
        IReadOnlyDictionary<string, IReadOnlyList<string>> AmbiguousExitNames)
    {
        /// <summary>Attempts to resolve an extract name to a single map id.</summary>
        /// <param name="exitName">Extract/exit identifier or display name.</param>
        /// <param name="mapId">Resolved map id when successful.</param>
        /// <returns>True when the name is known and unambiguous.</returns>
        public bool TryResolve(string? exitName, out string? mapId)
        {
            mapId = null;
            if (string.IsNullOrWhiteSpace(exitName))
            {
                return false;
            }

            if (AmbiguousExitNames.ContainsKey(exitName))
            {
                return false;
            }

            return ExitNameToMapId.TryGetValue(exitName, out mapId);
        }

        /// <summary>
        /// Attempts to resolve an extract name to a single map id, using a preferred canonical map id
        /// to break ties when the exit name is known to appear on multiple maps.
        /// </summary>
        /// <param name="exitName">Extract/exit identifier or display name.</param>
        /// <param name="preferredCanonicalMapId">Preferred canonical map id (e.g. from quest/location scope).</param>
        /// <param name="mapId">Resolved map id when successful.</param>
        /// <returns>True when resolved deterministically.</returns>
        public bool TryResolve(string? exitName, string? preferredCanonicalMapId, out string? mapId)
        {
            mapId = null;

            if (string.IsNullOrWhiteSpace(exitName))
            {
                return false;
            }

            if (ExitNameToMapId.TryGetValue(exitName, out var direct) && !string.IsNullOrWhiteSpace(direct))
            {
                mapId = direct;
                return true;
            }

            if (!AmbiguousExitNames.TryGetValue(exitName, out var candidates) || candidates is null || candidates.Count == 0)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(preferredCanonicalMapId))
            {
                for (var i = 0; i < candidates.Count; i++)
                {
                    if (string.Equals(candidates[i], preferredCanonicalMapId, StringComparison.OrdinalIgnoreCase))
                    {
                        mapId = candidates[i];
                        return true;
                    }
                }

                var preferredCanonical = MapIdentityRegistry.TryResolveCanonicalId(preferredCanonicalMapId) ?? preferredCanonicalMapId;
                for (var i = 0; i < candidates.Count; i++)
                {
                    if (string.Equals(candidates[i], preferredCanonical, StringComparison.OrdinalIgnoreCase))
                    {
                        mapId = candidates[i];
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
