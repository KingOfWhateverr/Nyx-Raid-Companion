using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class TaskNotesStore
{
    internal const int CurrentSchemaVersion = RaidBoardVersions.Schemas.TaskNotes;
    internal const int MaxNotesPerProfile = 500;
    internal const int MaxNoteLength = 1000;
    private const string FileName = "notes.json";

    private static readonly IReadOnlyDictionary<string, string> s_emptyNotes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;
    private readonly string? _customFilePath;

    private bool _loaded;
    private TaskNotesDocumentDto _document = new();

    public TaskNotesStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(filePath: null, logger)
    {
    }

    internal TaskNotesStore(string? filePath, ISptLogger<NyxRaidCompanionMod>? logger = null)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public IReadOnlyDictionary<string, string> GetNotes(string? profileId) => GetNotesSnapshot(profileId).Notes;

    public bool HasProfileEntry(string? profileId) => GetNotesSnapshot(profileId).Initialized;

    internal (IReadOnlyDictionary<string, string> Notes, bool Initialized) GetNotesSnapshot(string? profileId)
    {
        var normalizedProfileId = profileId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProfileId))
        {
            return (s_emptyNotes, false);
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _document.Profiles.TryGetValue(normalizedProfileId, out var notes)
                ? (new Dictionary<string, string>(notes, StringComparer.OrdinalIgnoreCase), true)
                : (s_emptyNotes, false);
        }
    }

    public IReadOnlyDictionary<string, string> SetNote(string? profileId, string? taskId, string? note)
        => SetNote(profileId, taskId, note, out _);

    internal IReadOnlyDictionary<string, string> SetNote(string? profileId, string? taskId, string? note, out bool limitReached)
    {
        limitReached = false;
        var normalizedProfileId = profileId?.Trim();
        var normalizedTaskId = taskId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProfileId) || string.IsNullOrWhiteSpace(normalizedTaskId))
        {
            return GetNotes(profileId);
        }

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);

            var map = _document.Profiles.TryGetValue(normalizedProfileId, out var existing)
                ? new Dictionary<string, string>(existing, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var normalizedNote = NormalizeNote(note);
            if (normalizedNote is null)
            {
                map.Remove(normalizedTaskId);
            }
            else if (map.ContainsKey(normalizedTaskId) || map.Count < MaxNotesPerProfile)
            {
                map[normalizedTaskId] = normalizedNote;
            }
            else
            {
                _logger?.Warning(
                    $"{NyxRaidCompanionMod.LogPrefix} Task note limit ({MaxNotesPerProfile}) reached for profile '{normalizedProfileId}'. Ignoring new note for '{normalizedTaskId}'.");
                limitReached = true;
                return map;
            }

            CommitProfileNotesLocked(normalizedProfileId, map);
            return new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
        }
    }

    public IReadOnlyDictionary<string, string> ReplaceNotes(
        string? profileId,
        IReadOnlyDictionary<string, string>? notes)
    {
        var normalizedProfileId = profileId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProfileId))
        {
            return s_emptyNotes;
        }

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);

            var normalizedMap = NormalizeProfileNotes(notes);
            CommitProfileNotesLocked(normalizedProfileId, normalizedMap);
            return new Dictionary<string, string>(normalizedMap, StringComparer.OrdinalIgnoreCase);
        }
    }

    internal static string? NormalizeNote(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return trimmed.Length > MaxNoteLength
            ? trimmed[..MaxNoteLength]
            : trimmed;
    }

    private void CommitProfileNotesLocked(string profileId, Dictionary<string, string> map)
    {
        var nextDocument = new TaskNotesDocumentDto
        {
            SchemaVersion = _document.SchemaVersion,
            Profiles = new Dictionary<string, Dictionary<string, string>>(_document.Profiles, StringComparer.OrdinalIgnoreCase),
        };

        nextDocument.Profiles[profileId] = map;

        JsonFileBackedStore.Save(ResolvePath(), nextDocument, Sanitize);
        _document = nextDocument;
        _loaded = true;
    }

    private void EnsureLoaded(bool forWrite = false)
    {
        if (_loaded && !forWrite)
        {
            return;
        }

        var path = ResolvePath();
        var result = JsonFileBackedStore.Load<TaskNotesDocumentDto>(path, CurrentSchemaVersion, Sanitize, LogLoadFailure);
        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _document = result.Value ?? new TaskNotesDocumentDto();
        }
    }

    private void LogLoadFailure(string message)
        => _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Task notes: {message}");

    private static TaskNotesDocumentDto? Sanitize(TaskNotesDocumentDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var profiles = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { dto.LegacyNotes, dto.TaskNotes, dto.Profiles })
        {
            foreach (var (rawProfileId, notes) in source ?? [])
            {
                if (string.IsNullOrWhiteSpace(rawProfileId) || notes is null)
                {
                    continue;
                }

                var profileId = rawProfileId.Trim();
                if (!profiles.TryGetValue(profileId, out var mergedNotes))
                {
                    mergedNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    profiles[profileId] = mergedNotes;
                }

                foreach (var (taskId, note) in notes)
                {
                    mergedNotes[taskId.Trim()] = note;
                }
            }
        }

        return new TaskNotesDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            Profiles = profiles
                .Select(pair => (pair.Key, Notes: NormalizeProfileNotes(pair.Value)))
                .ToDictionary(pair => pair.Key, pair => pair.Notes, StringComparer.OrdinalIgnoreCase),
        };
    }

    private static Dictionary<string, string> NormalizeProfileNotes(IReadOnlyDictionary<string, string>? source)
    {
        var target = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is null || source.Count == 0)
        {
            return target;
        }

        foreach (var (rawTaskId, rawNote) in source.OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            var taskId = rawTaskId?.Trim();
            if (string.IsNullOrWhiteSpace(taskId))
            {
                continue;
            }

            var normalizedNote = NormalizeNote(rawNote);
            if (normalizedNote is null)
            {
                continue;
            }

            target[taskId] = normalizedNote;
            if (target.Count >= MaxNotesPerProfile)
            {
                break;
            }
        }

        return target;
    }

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed class TaskNotesDocumentDto
    {
        internal Dictionary<string, Dictionary<string, string>>? LegacyNotes { get; private set; }
        internal Dictionary<string, Dictionary<string, string>>? TaskNotes { get; private set; }

        [JsonPropertyName("questNotes")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, Dictionary<string, string>>? LegacyNoteProfiles { get => null; set => LegacyNotes = value; }

        [JsonPropertyName("taskNotes")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, Dictionary<string, string>>? TaskNoteProfiles { get => null; set => TaskNotes = value; }

        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("profiles")]
        public Dictionary<string, Dictionary<string, string>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
