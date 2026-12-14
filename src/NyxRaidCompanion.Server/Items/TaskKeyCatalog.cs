using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class TaskKeyCatalog
{
    private const string KeysRelativePath = "Assets/task-keys.json";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly IReadOnlyList<TaskKeyFileEntryDto> s_emptyEntries = Array.Empty<TaskKeyFileEntryDto>();
    private static readonly IReadOnlyList<TaskKeyRequirementDto> s_emptyRequirements = Array.Empty<TaskKeyRequirementDto>();

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;
    private readonly string? _customFilePath;
    private readonly bool _isInMemoryFixture;
    private KeySnapshot? _snapshot;

    public TaskKeyCatalog(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal TaskKeyCatalog(ISptLogger<NyxRaidCompanionMod>? logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    private TaskKeyCatalog(KeySnapshot snapshot)
    {
        _snapshot = snapshot;
        _isInMemoryFixture = true;
    }

    internal static TaskKeyCatalog CreateForTests(TaskKeyFileDto? dto)
        => new(BuildSnapshot(dto));

    public IReadOnlyList<TaskKeyFileEntryDto> GetEntriesForTask(string? taskId)
    {
        var normalizedTaskId = taskId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedTaskId))
        {
            return s_emptyEntries;
        }

        return EnsureLoaded().TasksById.TryGetValue(normalizedTaskId, out var entries)
            ? entries
            : s_emptyEntries;
    }

    public IReadOnlyList<TaskKeyRequirementDto> GetRequirementsForTask(
        string? taskId,
        SptDisplayNameResolver? displayNameResolver = null)
    {
        var entries = GetEntriesForTask(taskId);
        if (entries.Count == 0)
        {
            return s_emptyRequirements;
        }

        var result = new List<TaskKeyRequirementDto>(entries.Count);
        foreach (var entry in entries)
        {
            var resolvedLabel = displayNameResolver?.ItemNameOrTpl(entry.Tpl);
            var label = string.IsNullOrWhiteSpace(resolvedLabel) ? entry.Tpl : resolvedLabel;
            result.Add(new TaskKeyRequirementDto(
                TemplateId: entry.Tpl,
                Label: label,
                MapId: entry.MapId,
                Room: entry.Room,
                Optional: entry.Optional));
        }

        return result;
    }

    public static (string? ShortName, string? Description) GetLocalizedKeyText(
        string? keyTpl,
        SptDisplayNameResolver displayNameResolver)
    {
        var tpl = keyTpl?.Trim();
        if (string.IsNullOrEmpty(tpl))
        {
            return (null, null);
        }

        var shortName = displayNameResolver.TryGetGlobalLocaleValue($"{tpl} ShortName", out var localizedShortName)
            && !string.IsNullOrWhiteSpace(localizedShortName) ? localizedShortName : null;
        var description = displayNameResolver.TryGetGlobalLocaleValue($"{tpl} Description", out var localizedDescription)
            && !string.IsNullOrWhiteSpace(localizedDescription) ? localizedDescription : null;
        return (shortName, description);
    }

    internal string Version => EnsureLoaded().Version;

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

    public IReadOnlySet<string> GetAllKeyTemplateIds()
        => EnsureLoaded().AllKeyTemplateIds;

    private KeySnapshot EnsureLoaded()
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

    private KeySnapshot LoadFromDisk()
    {
        var path = ResolveKeysFilePath();
        if (path is null || !File.Exists(path))
        {
            _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Task keys file not found at '{path ?? KeysRelativePath}'. Using empty task key catalog.");
            return KeySnapshot.Empty;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<TaskKeyFileDto>(json, s_jsonOptions);
            if (dto is not null && dto.Version > RaidBoardVersions.Schemas.TaskKeys)
            {
                _logger?.Warning(
                    $"{NyxRaidCompanionMod.LogPrefix} Task keys file '{path}' declares version {dto.Version}, which is newer than supported version {RaidBoardVersions.Schemas.TaskKeys}. Loading best-effort.");
            }

            return BuildSnapshot(dto);
        }
        catch (Exception ex)
        {
            _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed to load '{path}': {ex.Message}. Using empty task key catalog.");
            return KeySnapshot.Empty;
        }
    }

    private string? ResolveKeysFilePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var assemblyCandidate = Path.Combine(ModPathResolver.GetAssemblyDirectory(), KeysRelativePath);
        if (File.Exists(assemblyCandidate))
        {
            return assemblyCandidate;
        }

        var baseCandidate = Path.Combine(AppContext.BaseDirectory, KeysRelativePath);
        return File.Exists(baseCandidate) ? baseCandidate : assemblyCandidate;
    }

    private static KeySnapshot BuildSnapshot(TaskKeyFileDto? dto)
    {
        if (dto?.Tasks is null || dto.Tasks.Count == 0)
        {
            return KeySnapshot.Empty;
        }

        var byTask = new Dictionary<string, IReadOnlyList<TaskKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase);
        var allTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawTaskId, rawEntries) in dto.Tasks)
        {
            var taskId = rawTaskId?.Trim();
            if (string.IsNullOrWhiteSpace(taskId) || rawEntries is null || rawEntries.Count == 0)
            {
                continue;
            }

            var normalizedEntries = new List<TaskKeyFileEntryDto>(rawEntries.Count);
            var seenTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawEntry in rawEntries)
            {
                if (rawEntry is null)
                {
                    continue;
                }

                var tpl = rawEntry.Tpl?.Trim();
                if (string.IsNullOrWhiteSpace(tpl) || !seenTpls.Add(tpl))
                {
                    continue;
                }

                var rawMap = rawEntry.MapId?.Trim() ?? string.Empty;
                var mapId = string.IsNullOrWhiteSpace(rawMap)
                    ? string.Empty
                    : (MapIdentityRegistry.TryResolveCanonicalId(rawMap) ?? rawMap);

                normalizedEntries.Add(new TaskKeyFileEntryDto
                {
                    Tpl = tpl,
                    MapId = mapId,
                    Room = rawEntry.Room?.Trim() ?? string.Empty,
                    Optional = rawEntry.Optional,
                });
                allTpls.Add(tpl);
            }

            if (normalizedEntries.Count > 0)
            {
                byTask[taskId] = normalizedEntries;
            }
        }

        var orderedByTask = byTask
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new { taskId = kv.Key, entries = kv.Value });
        var contentHash = Sha256Hex.Compute(JsonSerializer.Serialize(orderedByTask, s_jsonOptions));

        return new KeySnapshot(
            contentHash,
            contentHash,
            byTask,
            allTpls.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private sealed record KeySnapshot(
        string Version,
        string ContentHash,
        IReadOnlyDictionary<string, IReadOnlyList<TaskKeyFileEntryDto>> TasksById,
        FrozenSet<string> AllKeyTemplateIds)
    {
        public static KeySnapshot Empty { get; } = new(
            string.Empty,
            Sha256Hex.Compute("[]"),
            new Dictionary<string, IReadOnlyList<TaskKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase),
            Array.Empty<string>().ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }
}
