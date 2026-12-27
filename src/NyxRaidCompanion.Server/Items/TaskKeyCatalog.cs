using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class TaskKeyCatalog
{
    private const string KeysRelativePath = "Assets/task-keys.json";
    private const string LabsAccessKeycardTpl = "5c94bbff86f7747ee735c08f";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly IReadOnlyList<TaskKeyFileEntryDto> s_emptyEntries = Array.Empty<TaskKeyFileEntryDto>();
    private static readonly IReadOnlyList<TaskKeyRequirementDto> s_emptyRequirements = Array.Empty<TaskKeyRequirementDto>();

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;
    private readonly LocationTable? _locationTable;
    private readonly string? _customFilePath;
    private readonly bool _isInMemoryFixture;
    private KeySnapshot? _snapshot;

    public TaskKeyCatalog(
        ISptLogger<NyxRaidCompanionMod> logger,
        LocationTable? locationTable = null)
        : this(logger, filePath: null, locationTable)
    {
    }

    internal TaskKeyCatalog(
        ISptLogger<NyxRaidCompanionMod>? logger,
        string? filePath,
        LocationTable? locationTable = null)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        _locationTable = locationTable;
    }

    private TaskKeyCatalog(KeySnapshot snapshot, LocationTable? locationTable = null)
    {
        _snapshot = snapshot;
        _locationTable = locationTable;
        _isInMemoryFixture = true;
    }

    internal static TaskKeyCatalog CreateForTests(TaskKeyFileDto? dto, LocationTable? locationTable = null)
        => new(BuildSnapshot(dto), locationTable);

    public IReadOnlyList<TaskKeyFileEntryDto> GetEntriesForTask(string? taskId)
    {
        var normalizedTaskId = taskId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedTaskId))
        {
            return s_emptyEntries;
        }

        if (!EnsureLoaded().TasksById.TryGetValue(normalizedTaskId, out var entries))
        {
            return s_emptyEntries;
        }

        if (IsLabsEntryKeycardRequired())
        {
            return entries;
        }

        var filtered = entries.Where(static entry => !IsSuppressedLabsEntryKey(entry)).ToArray();
        return filtered.Length == 0 ? s_emptyEntries : filtered;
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

    internal string Version
    {
        get
        {
            var snapshot = EnsureLoaded();
            return IsLabsEntryKeycardRequired()
                ? snapshot.Version
                : Sha256Hex.Compute($"{snapshot.ContentHash}:labsEntry=0");
        }
    }

    public string GetContentHash()
    {
        var snapshot = EnsureLoaded();
        return IsLabsEntryKeycardRequired()
            ? snapshot.ContentHash
            : Sha256Hex.Compute($"{snapshot.ContentHash}:labsEntry=0");
    }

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
    {
        var snapshot = EnsureLoaded();
        if (IsLabsEntryKeycardRequired() || !snapshot.AllKeyTemplateIds.Contains(LabsAccessKeycardTpl))
        {
            return snapshot.AllKeyTemplateIds;
        }

        var stillReferenced = snapshot.TasksById.Values
            .SelectMany(static entries => entries)
            .Any(static entry => !IsSuppressedLabsEntryKey(entry)
                && string.Equals(entry.Tpl, LabsAccessKeycardTpl, StringComparison.OrdinalIgnoreCase));
        if (stillReferenced)
        {
            return snapshot.AllKeyTemplateIds;
        }

        return snapshot.AllKeyTemplateIds
            .Where(static tpl => !string.Equals(tpl, LabsAccessKeycardTpl, StringComparison.OrdinalIgnoreCase))
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsSuppressedLabsEntryKey(TaskKeyFileEntryDto entry)
        => string.Equals(entry.MapId, "laboratory", StringComparison.OrdinalIgnoreCase)
           && string.Equals(entry.Tpl, LabsAccessKeycardTpl, StringComparison.OrdinalIgnoreCase);

    private bool IsLabsEntryKeycardRequired()
    {
        if (_locationTable?.GetDictionary() is not { Count: > 0 } locations)
        {
            return true;
        }

        Location? labLocation = null;
        foreach (var (key, location) in locations)
        {
            if (location is null)
            {
                continue;
            }

            if (string.Equals(key, "laboratory", StringComparison.OrdinalIgnoreCase)
                || string.Equals(location.Base?.Id?.Trim(), "laboratory", StringComparison.OrdinalIgnoreCase))
            {
                labLocation = location;
                break;
            }
        }

        labLocation ??= _locationTable.Laboratory;
        if (labLocation?.Base?.AccessKeys is { } accessKeys)
        {
            return accessKeys.Any(static k =>
                string.Equals(k?.Trim(), LabsAccessKeycardTpl, StringComparison.OrdinalIgnoreCase));
        }

        return true;
    }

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
                    : (RaidBoardUiMetadataHelper.NormalizeMapBucketId(rawMap) ?? rawMap);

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
