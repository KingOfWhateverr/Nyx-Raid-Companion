using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class TaskMapOverrideCatalog
{
    private const string OverridesRelativePath = "Assets/task-map-overrides.json";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;
    private readonly string? _customFilePath;
    private readonly bool _isInMemoryFixture;
    private OverrideSnapshot? _snapshot;

    public TaskMapOverrideCatalog(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal TaskMapOverrideCatalog(ISptLogger<NyxRaidCompanionMod>? logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    private TaskMapOverrideCatalog(OverrideSnapshot snapshot)
    {
        _snapshot = snapshot;
        _isInMemoryFixture = true;
    }

    internal static TaskMapOverrideCatalog CreateForTests(TaskMapOverrideFileDto? dto)
    {
        return new TaskMapOverrideCatalog(BuildSnapshot(dto));
    }

    public bool TryResolveScoped(string? taskId, string? conditionId, out IReadOnlyList<string> mapIds)
    {
        var q = taskId?.Trim();
        var c = conditionId?.Trim();
        if (string.IsNullOrWhiteSpace(q) || string.IsNullOrWhiteSpace(c))
        {
            mapIds = Array.Empty<string>();
            return false;
        }

        var snapshot = EnsureLoaded();
        if (snapshot.ScopedOverrides.TryGetValue($"{q}:{c}", out var found) && found.Count > 0)
        {
            mapIds = found;
            return true;
        }

        mapIds = Array.Empty<string>();
        return false;
    }

    public bool TryResolveToken(string? token, out IReadOnlyList<string> mapIds)
    {
        var normalized = token?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            mapIds = Array.Empty<string>();
            return false;
        }

        var snapshot = EnsureLoaded();
        if (snapshot.TokenOverrides.TryGetValue(normalized, out var found) && found.Count > 0)
        {
            mapIds = found;
            return true;
        }

        mapIds = Array.Empty<string>();
        return false;
    }

    public string GetContentHash() => EnsureLoaded().ContentHash;

    public void Invalidate()
    {
        lock (_gate)
        {
            if (!_isInMemoryFixture)
            {
                System.Threading.Volatile.Write(ref _snapshot, null);
            }
        }
    }

    private OverrideSnapshot EnsureLoaded()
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

            _snapshot = LoadFromDisk();
            return _snapshot;
        }
    }

    private OverrideSnapshot LoadFromDisk()
    {
        var path = ResolveOverridesFilePath();
        if (path is null || !File.Exists(path))
        {
            _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Map overrides file not found at '{path ?? OverridesRelativePath}'. Using empty overrides.");
            return OverrideSnapshot.Empty;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<TaskMapOverrideFileDto>(json, s_jsonOptions);
            if (dto is not null && dto.Version > RaidBoardVersions.Schemas.TaskMapOverrides)
            {
                _logger?.Warning(
                    $"{NyxRaidCompanionMod.LogPrefix} Map overrides '{path}' declares version {dto.Version}, which is newer than supported version {RaidBoardVersions.Schemas.TaskMapOverrides}. Loading best-effort.");
            }

            return BuildSnapshot(dto);
        }
        catch (Exception ex)
        {
            _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed to load '{path}': {ex.Message}. Using empty overrides.");
            return OverrideSnapshot.Empty;
        }
    }

    private string? ResolveOverridesFilePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var assemblyCandidate = Path.Combine(ModPathResolver.GetAssemblyDirectory(), OverridesRelativePath);
        if (File.Exists(assemblyCandidate))
        {
            return assemblyCandidate;
        }

        var baseCandidate = Path.Combine(AppContext.BaseDirectory, OverridesRelativePath);
        return File.Exists(baseCandidate) ? baseCandidate : assemblyCandidate;
    }

    private static OverrideSnapshot BuildSnapshot(TaskMapOverrideFileDto? dto)
    {
        if (dto is null)
        {
            return OverrideSnapshot.Empty;
        }

        var scoped = NormalizeDictionary(dto.ScopedOverrides);
        var tokens = NormalizeDictionary(dto.TokenOverrides);
        return new OverrideSnapshot(ComputeSnapshotHash(scoped, tokens), scoped, tokens);
    }

    private static string ComputeSnapshotHash(
        IReadOnlyDictionary<string, IReadOnlyList<string>> scoped,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tokens)
    {
        var normalizedPayload = new
        {
            scoped = scoped
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new { key = kv.Key, maps = kv.Value }),
            tokens = tokens
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new { key = kv.Key, maps = kv.Value }),
        };

        return Sha256Hex.Compute(JsonSerializer.Serialize(normalizedPayload, s_jsonOptions));
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> NormalizeDictionary(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? source)
    {
        var target = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return target;
        }

        foreach (var (rawKey, rawMaps) in source)
        {
            var key = rawKey?.Trim();
            if (string.IsNullOrWhiteSpace(key) || rawMaps is null || rawMaps.Count == 0)
            {
                continue;
            }

            var normalizedMaps = NormalizeMaps(rawMaps);
            if (normalizedMaps.Count > 0)
            {
                target[key] = normalizedMaps;
            }
        }

        return target;
    }

    private static IReadOnlyList<string> NormalizeMaps(IReadOnlyList<string> rawMaps)
    {
        var resolved = new List<string>(rawMaps.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawMap in rawMaps)
        {
            if (string.IsNullOrWhiteSpace(rawMap))
            {
                continue;
            }

            var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(rawMap.Trim());
            if (!string.IsNullOrWhiteSpace(resolvedMapId) && seen.Add(resolvedMapId))
            {
                resolved.Add(resolvedMapId);
            }
        }

        if (resolved.Count <= 1)
        {
            return resolved;
        }

        return resolved
            .OrderBy(MapIdentityRegistry.GetUiOrderIndex)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private sealed record OverrideSnapshot(
        string ContentHash,
        IReadOnlyDictionary<string, IReadOnlyList<string>> ScopedOverrides,
        IReadOnlyDictionary<string, IReadOnlyList<string>> TokenOverrides)
    {
        private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> s_emptyMap =
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

        public static OverrideSnapshot Empty { get; } = new(
            ComputeSnapshotHash(s_emptyMap, s_emptyMap),
            s_emptyMap,
            s_emptyMap);
    }
}
