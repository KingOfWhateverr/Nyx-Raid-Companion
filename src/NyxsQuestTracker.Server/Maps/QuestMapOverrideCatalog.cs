using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class QuestMapOverrideCatalog
{
    private const string OverridesRelativePath = "Assets/quest-map-overrides.json";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod>? _logger;
    private readonly string? _customFilePath;
    private OverrideSnapshot? _snapshot;

    public QuestMapOverrideCatalog(ISptLogger<NyxsQuestTrackerMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal QuestMapOverrideCatalog(ISptLogger<NyxsQuestTrackerMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    private QuestMapOverrideCatalog(OverrideSnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    internal static QuestMapOverrideCatalog CreateForTests(QuestMapOverrideFileDto? dto)
    {
        return new QuestMapOverrideCatalog(BuildSnapshot(dto));
    }

    public bool TryResolveScoped(string? questId, string? conditionId, out IReadOnlyList<string> mapIds)
    {
        var q = questId?.Trim();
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

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetScopedOverrides()
        => EnsureLoaded().ScopedOverrides;

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetTokenOverrides()
        => EnsureLoaded().TokenOverrides;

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
            _logger?.Warning($"[Nyx's Quest Tracker] Map overrides file not found at '{path ?? OverridesRelativePath}'. Using empty overrides.");
            return OverrideSnapshot.Empty;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<QuestMapOverrideFileDto>(json, s_jsonOptions);
            if (dto is not null && dto.Version > QuestBoardVersions.Schemas.QuestMapOverrides)
            {
                _logger?.Warning(
                    $"[Nyx's Quest Tracker] Map overrides '{path}' declares version {dto.Version}, which is newer than supported version {QuestBoardVersions.Schemas.QuestMapOverrides}. Loading best-effort.");
            }

            return BuildSnapshot(dto);
        }
        catch (Exception ex)
        {
            _logger?.Warning($"[Nyx's Quest Tracker] Failed to load '{path}': {ex.Message}. Using empty overrides.");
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

    private static OverrideSnapshot BuildSnapshot(QuestMapOverrideFileDto? dto)
    {
        if (dto is null)
        {
            return OverrideSnapshot.Empty;
        }

        var scoped = NormalizeDictionary(dto.ScopedOverrides);
        var tokens = NormalizeDictionary(dto.TokenOverrides);
        return new OverrideSnapshot(scoped, tokens);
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

            var canonical = MapIdentityRegistry.TryResolveCanonicalId(rawMap.Trim());
            if (!string.IsNullOrWhiteSpace(canonical) && seen.Add(canonical))
            {
                resolved.Add(canonical);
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
        IReadOnlyDictionary<string, IReadOnlyList<string>> ScopedOverrides,
        IReadOnlyDictionary<string, IReadOnlyList<string>> TokenOverrides)
    {
        public static OverrideSnapshot Empty { get; } = new(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));
    }
}
