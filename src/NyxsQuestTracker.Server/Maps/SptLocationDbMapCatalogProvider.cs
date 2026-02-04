using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Loads and caches map display-name data from the SPT location database.
/// </summary>
/// <remarks>
/// This is a best-effort helper used to enrich <c>MapRefDto.Name</c> for concrete EFT locations.
/// It does not participate in zone-to-map resolution (which uses objective rule tables).
/// </remarks>
/// <summary>
/// Loads a <see cref="MapCatalog"/> from the local SPT locations database on disk.
/// </summary>
[Injectable]
public sealed class SptLocationDbMapCatalogProvider
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly ISptDatabasePathResolver _pathResolver;

    private readonly object _gate = new();
    private MapCatalog? _cached;
    private MapCatalogDiagnosticsDto? _cachedDiagnostics;
    private IReadOnlyDictionary<string, string>? _cachedLocaleEn;
    private bool _attemptedLoad;
    /// <summary>Creates a provider that reads map data from the SPT location DB on demand.</summary>
    /// <param name="logger">Logger for diagnostics.</param>
    public SptLocationDbMapCatalogProvider(
        ISptLogger<NyxsQuestTrackerMod> logger,
        ISptDatabasePathResolver pathResolver)
    {
        _logger = logger;
        _pathResolver = pathResolver;
    }
    /// <summary>Returns the cached map catalog, loading it from disk if needed.</summary>
    public MapCatalog? GetOrLoad()
    {
        if (_attemptedLoad)
        {
            return _cached;
        }

        lock (_gate)
        {
            if (_attemptedLoad)
            {
                return _cached;
            }

            var (catalog, diagnostics) = TryLoad();
            _cached = catalog;
            _cachedDiagnostics = diagnostics;
            _attemptedLoad = true;
            return _cached;
        }
    }
    /// <summary>Clears the cached catalog so it will be reloaded on the next request.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _cached = null;
            _cachedDiagnostics = null;
            _cachedLocaleEn = null;
            _attemptedLoad = false;
        }
    }
    /// <summary>Returns diagnostics about the last catalog load attempt.</summary>
    public MapCatalogDiagnosticsDto GetDiagnostics()
    {
        GetOrLoad();
        return _cachedDiagnostics ?? new MapCatalogDiagnosticsDto(
            CatalogAvailable: false,
            LocationsDirectory: null,
            MapCount: 0
        );
    }

    private (MapCatalog? Catalog, MapCatalogDiagnosticsDto Diagnostics) TryLoad()
    {
        try
        {
            var locationsDir = _pathResolver.FindLocationsDirectory(out var probed);
            if (locationsDir is null)
            {
                _logger.Warning("[Nyx''s Quest Tracker] Could not locate locations database directory; map resolution will be unavailable.");
                return (null, new MapCatalogDiagnosticsDto(false, null, 0, probed));
            }

			var mapsById = new Dictionary<string, MapCatalogEntry>(StringComparer.OrdinalIgnoreCase);
            var aliasToMapId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

			var locationFileCount = 0;
			var canonicalResolvedCount = 0;
			var canonicalUnresolvedCount = 0;

            // Modern SPT layout: <root>/locations/<locId>/base.json
            foreach (var locDir in Directory.EnumerateDirectories(locationsDir))
            {
                var folderMapId = new DirectoryInfo(locDir).Name;
                var candidate = Path.Combine(locDir, "base.json");
                if (!File.Exists(candidate))
                {
                    candidate = Directory.EnumerateFiles(locDir, "*.json", SearchOption.TopDirectoryOnly)
                        .FirstOrDefault() ?? string.Empty;
                }

                if (string.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
                {
                    continue;
                }

				locationFileCount++;
				TryParseLocationFile(candidate, folderMapId, locationsDir, mapsById, aliasToMapId, ref canonicalResolvedCount, ref canonicalUnresolvedCount);
            }

            // Legacy layouts: locations/*.json
            foreach (var file in Directory.EnumerateFiles(locationsDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                var fileMapId = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(fileMapId))
                {
                    continue;
                }

				locationFileCount++;
				TryParseLocationFile(file, fileMapId, locationsDir, mapsById, aliasToMapId, ref canonicalResolvedCount, ref canonicalUnresolvedCount);
            }

            // Ensure known canonical maps exist even if missing on disk (e.g. Terminal).
            // The canonical UI ordering and baseline vocabulary live in NyxsQuestTracker.Core.
            foreach (var canonicalId in MapIdentityRegistry.CanonicalIdsInUiOrder)
            {
                var pretty = MapDisplayNameResolver.TryGetDisplayName(canonicalId) ?? canonicalId;
                if (!mapsById.ContainsKey(canonicalId))
                {
                    mapsById[canonicalId] = new MapCatalogEntry(canonicalId, pretty);
                }

                // Seed canonical + pretty-name aliases for curated maps even when the map record is missing on disk.
                // First-wins, never overwrite file-derived aliases.
                SeedAliasIfAbsent(aliasToMapId, canonicalId, canonicalId);
                SeedAliasIfAbsent(aliasToMapId, pretty, canonicalId);
                SeedAliasIfAbsent(aliasToMapId, pretty.Replace(" ", string.Empty), canonicalId);
            }

            // Seed authoritative alias vocabulary from Core (short aliases, collapse rules, MongoId-style ids).
            foreach (var kvp in MapIdentityRegistry.AliasToCanonicalId)
            {
                SeedAliasIfAbsent(aliasToMapId, kvp.Key, kvp.Value);
            }
            foreach (var kvp in MapIdentityRegistry.MongoIdToCanonicalId)
            {
                SeedAliasIfAbsent(aliasToMapId, kvp.Key, kvp.Value);
            }

            // Seed human-facing pretty-name aliases known to the resolver (strict, reviewable vocabulary).
            foreach (var pretty in MapDisplayNameResolver.AllDisplayNames())
            {
                var canonical = MapDisplayNameResolver.TryGetCanonicalMapId(pretty);
                if (canonical is null)
                {
                    continue;
                }

                SeedAliasIfAbsent(aliasToMapId, pretty, canonical);
                SeedAliasIfAbsent(aliasToMapId, pretty.Replace(" ", string.Empty), canonical);
            }

			var catalog = new MapCatalog(mapsById, aliasToMapId);
            var diagnostics = new MapCatalogDiagnosticsDto(
                CatalogAvailable: true,
                LocationsDirectory: locationsDir,
                MapCount: mapsById.Count,
                ProbedLocationsDirectories: probed,
				LocationFileCount: locationFileCount,
				CanonicalMapResolvedCount: canonicalResolvedCount,
				CanonicalMapUnresolvedCount: canonicalUnresolvedCount,
				AliasCount: aliasToMapId.Count);
            return (catalog, diagnostics);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Failed to load map catalog: {ex}");
            return (null, new MapCatalogDiagnosticsDto(false, null, 0));
        }
    }


    private void TryParseLocationFile(
        string filePath,
        string fileMapId,
        string locationsDir,
        Dictionary<string, MapCatalogEntry> mapsById,
        Dictionary<string, string> aliasToMapId,
        ref int canonicalResolvedCount,
        ref int canonicalUnresolvedCount)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(filePath), new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            var root = doc.RootElement;
            var hasBase = root.TryGetPropertyIgnoreCase("base", out var baseObj);
            var baseEl = hasBase ? baseObj : root;

            var parsedMapId =
                baseEl.TryGetStringIgnoreCase("_Id") ??
                baseEl.TryGetStringIgnoreCase("Id") ??
                fileMapId;

            var rawName =
                baseEl.TryGetStringIgnoreCase("Name") ??
                baseEl.TryGetStringIgnoreCase("NameId") ??
                baseEl.TryGetStringIgnoreCase("name");

            string? resolvedName = ResolveMapName(rawName, parsedMapId, locationsDir);

            // Choose canonical map id. If we can't, skip adding a map entry (but still harvest aliases).
			var canonicalMapId = ResolveCanonicalMapId(fileMapId, parsedMapId, rawName, resolvedName);
			if (canonicalMapId is null)
			{
				canonicalUnresolvedCount++;
			}
			else
			{
				canonicalResolvedCount++;
			}

			// If we know the canonical id, prefer our curated display name for certain maps where the locale
			// is not specific enough (e.g., Factory day vs night).
			if (canonicalMapId is not null && KnownMapNamesById.TryGetValue(canonicalMapId, out var curated) &&
				(!string.IsNullOrWhiteSpace(curated)) &&
				(string.IsNullOrWhiteSpace(resolvedName) ||
				 string.Equals(resolvedName, "Factory", StringComparison.OrdinalIgnoreCase)))
			{
				resolvedName = curated;
			}

            if (canonicalMapId is not null)
            {
                if (mapsById.TryGetValue(canonicalMapId, out var existing))
                {
					// Merge: prevents “same map twice (blank + populated)” when SPT has multiple records/ids for one map.
                    mapsById[canonicalMapId] = new MapCatalogEntry(
                        canonicalMapId,
                        string.IsNullOrWhiteSpace(existing.Name) ? resolvedName : existing.Name);
                }
                else
                {
					mapsById[canonicalMapId] = new MapCatalogEntry(canonicalMapId, resolvedName);
                }
            }

            // Aliases: raw IDs and best-effort names map to the canonical id (when known).
            if (canonicalMapId is not null)
            {
                aliasToMapId[fileMapId] = canonicalMapId;
                aliasToMapId[parsedMapId] = canonicalMapId;

                if (!string.IsNullOrWhiteSpace(resolvedName))
                {
                    aliasToMapId[resolvedName] = canonicalMapId;
                    aliasToMapId[resolvedName.Replace(" ", string.Empty)] = canonicalMapId;
                }
            }

        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] Failed to parse location file '{filePath}': {ex.Message}");
        }
    }

	private static void SeedAliasIfAbsent(Dictionary<string, string> aliasToMapId, string alias, string mapId)
	{
		if (string.IsNullOrWhiteSpace(alias))
		{
			return;
		}

		if (!aliasToMapId.ContainsKey(alias))
		{
			aliasToMapId[alias] = mapId;
		}
	}

    private string? ResolveMapName(string? rawName, string parsedMapId, string locationsDir)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return KnownMapNamesById.TryGetValue(parsedMapId, out var known) ? known : null;
        }

        var candidate = rawName.Trim();

		// Some layouts place a MongoId-like value in Name/NameId. Treat it as an ID, not a human name.
		if (LooksLikeMongoId(candidate))
		{
			return MapDisplayNameResolver.TryGetDisplayName(candidate);
		}

        if (!LooksLikeLocaleKey(candidate))
        {
            return candidate;
        }

        var locale = GetLocaleEn(locationsDir);
        if (locale.TryGetValue(candidate, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        if (locale.TryGetValue($"{candidate} name", out resolved) && !string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        if (locale.TryGetValue($"{parsedMapId} name", out resolved) && !string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        return candidate;
    }

    private IReadOnlyDictionary<string, string> GetLocaleEn(string locationsDir)
    {
        if (_cachedLocaleEn is not null)
        {
            return _cachedLocaleEn;
        }

        lock (_gate)
        {
            if (_cachedLocaleEn is not null)
            {
                return _cachedLocaleEn;
            }

            _cachedLocaleEn = LoadLocaleEn(locationsDir);
            return _cachedLocaleEn;
        }
    }

    private static IReadOnlyDictionary<string, string> LoadLocaleEn(string locationsDir)
    {
        try
        {
            // locationsDir = .../database/locations
            // locales are typically .../database/locales/global/en.json
            var dbDir = Directory.GetParent(locationsDir)?.FullName;
            if (dbDir is null)
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var localeFile = Path.Combine(dbDir, "locales", "global", "en.json");
            if (!File.Exists(localeFile))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            using var doc = JsonDocument.Parse(File.ReadAllBytes(localeFile));
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.String)
                {
                    var v = p.Value.GetString();
                    if (!string.IsNullOrWhiteSpace(v))
                    {
                        dict[p.Name] = v!;
                    }
                }
            }

            return dict;
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string? ResolveCanonicalMapId(string fileMapId, string parsedMapId, string? resolvedName)
    {
		return ResolveCanonicalMapId(fileMapId, parsedMapId, rawName: null, resolvedName: resolvedName);
    }

	private static string? ResolveCanonicalMapId(string fileMapId, string parsedMapId, string? rawName, string? resolvedName)
	{
		static string? Normalize(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

		// Prefer explicit canonical/alias resolution from the Core registry.
		var candidates = new[]
		{
			Normalize(parsedMapId),
			Normalize(fileMapId),
			Normalize(rawName),
			Normalize(resolvedName),
		};

		foreach (var c in candidates)
		{
			if (c is null)
			{
				continue;
			}

			// Ground Zero: collapse high/low variants.
			if (string.Equals(c, "sandbox_high", StringComparison.OrdinalIgnoreCase))
			{
				return "sandbox";
			}

			var byRegistry = MapIdentityRegistry.TryResolveCanonicalId(c);
			if (!string.IsNullOrWhiteSpace(byRegistry))
			{
				return byRegistry;
			}

			// Human-facing pretty name, or other conservative fallback rules.
			var byPretty = MapDisplayNameResolver.TryGetCanonicalMapId(c);
			if (!string.IsNullOrWhiteSpace(byPretty))
			{
				return byPretty;
			}
		}

		return null;
	}

    private static bool LooksLikeLocaleKey(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

		// Locale keys are typically token-ish (no spaces) and include separators.
		// This is intentionally conservative so we don't treat raw IDs as locale keys.
		if (value.Contains(' '))
		{
			return false;
		}

		return value.Contains('_') || value.Contains('.') || value.Contains('/') || value.Contains('\\');
    }

	private static bool LooksLikeMongoId(string value)
	{
		if (value.Length != 24)
		{
			return false;
		}

		for (var i = 0; i < value.Length; i++)
		{
			var c = value[i];
			var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
			if (!isHex)
			{
				return false;
			}
		}

		return true;
	}

}
