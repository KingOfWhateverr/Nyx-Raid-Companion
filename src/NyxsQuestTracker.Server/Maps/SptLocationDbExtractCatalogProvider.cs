using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Loads and caches extract (exit) names from each location's <c>allExtracts</c> file in the SPT location database.
/// </summary>
/// <remarks>
/// This is used to infer a map for ExitStatus objectives when paired with an ExitName condition.
/// </remarks>
[Injectable]
public sealed class SptLocationDbExtractCatalogProvider
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly ISptDatabasePathResolver _pathResolver;

    private readonly object _gate = new();
    private bool _attemptedLoad;
    private ExtractCatalog? _cached;

    /// <summary>Creates the extract (exit) catalog provider.</summary>
    /// <param name="logger">SPT logger.</param>
    public SptLocationDbExtractCatalogProvider(
        ISptLogger<NyxsQuestTrackerMod> logger,
        ISptDatabasePathResolver pathResolver)
    {
        _logger = logger;
        _pathResolver = pathResolver;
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
            var locationsDir = _pathResolver.FindLocationsDirectory(out var probed);
            if (locationsDir is null)
            {
                _logger.Warning($"[Nyx''s Quest Tracker] Could not locate locations directory for extract catalog. Probed: {string.Join(" | ", probed)}");
                return null;
            }

            var exitToMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ambiguous = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var locDir in Directory.EnumerateDirectories(locationsDir))
            {
                var mapId = new DirectoryInfo(locDir).Name;

                var file = Path.Combine(locDir, "allExtracts.json");
                if (!File.Exists(file))
                {
                    // Some packs may use different casing.
                    file = Path.Combine(locDir, "allExtracts.JSON");
                    if (!File.Exists(file))
                    {
                        continue;
                    }
                }

                foreach (var exitName in ReadExtractNames(file))
                {
                    if (string.IsNullOrWhiteSpace(exitName))
                    {
                        continue;
                    }

                    if (ambiguous.TryGetValue(exitName, out var set))
                    {
                        set.Add(mapId);
                        continue;
                    }

                    if (exitToMap.TryGetValue(exitName, out var existing))
                    {
                        if (!string.Equals(existing, mapId, StringComparison.OrdinalIgnoreCase))
                        {
                            exitToMap.Remove(exitName);
                            ambiguous[exitName] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { existing, mapId };
                        }

                        continue;
                    }

                    exitToMap[exitName] = mapId;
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

    private static IEnumerable<string> ReadExtractNames(string filePath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(filePath), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        // Expected shape: array of objects with "name" or "Name".
        // Some packs may wrap in an object; handle common variants.
        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetPropertyIgnoreCase("allExtracts", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                root = arr;
            }
        }

        if (root.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var el in root.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (el.TryGetPropertyIgnoreCase("name", out var n) && n.ValueKind == JsonValueKind.String)
            {
                yield return n.GetString() ?? string.Empty;
                continue;
            }

            if (el.TryGetPropertyIgnoreCase("Name", out var n2) && n2.ValueKind == JsonValueKind.String)
            {
                yield return n2.GetString() ?? string.Empty;
            }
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
    }
}