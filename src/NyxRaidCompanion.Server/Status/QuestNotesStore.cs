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
public sealed class QuestNotesStore
{
    internal const int CurrentSchemaVersion = RaidBoardVersions.Schemas.QuestNotes;
    internal const int MaxNotesPerProfile = 500;
    internal const int MaxNoteLength = 1000;
    private const string FileName = "notes.json";

    private static readonly IReadOnlyDictionary<string, string> s_emptyNotes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod>? _logger;
    private readonly string? _customFilePath;

    private bool _loaded;
    private QuestNotesDocumentDto _document = new();

    public QuestNotesStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(filePath: null, logger)
    {
    }

    internal QuestNotesStore(string? filePath, ISptLogger<NyxRaidCompanionMod>? logger = null)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public IReadOnlyDictionary<string, string> GetNotes(string? profileId)
    {
        var normalizedProfileId = profileId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProfileId))
        {
            return s_emptyNotes;
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _document.Profiles.TryGetValue(normalizedProfileId, out var notes)
                ? new Dictionary<string, string>(notes, StringComparer.OrdinalIgnoreCase)
                : s_emptyNotes;
        }
    }

    public IReadOnlyDictionary<string, string> SetNote(string? profileId, string? questId, string? note)
    {
        var normalizedProfileId = profileId?.Trim();
        var normalizedQuestId = questId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedProfileId) || string.IsNullOrWhiteSpace(normalizedQuestId))
        {
            return GetNotes(profileId);
        }

        lock (_gate)
        {
            EnsureLoaded();

            var map = _document.Profiles.TryGetValue(normalizedProfileId, out var existing)
                ? new Dictionary<string, string>(existing, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var normalizedNote = NormalizeNote(note);
            if (normalizedNote is null)
            {
                map.Remove(normalizedQuestId);
            }
            else if (map.ContainsKey(normalizedQuestId) || map.Count < MaxNotesPerProfile)
            {
                map[normalizedQuestId] = normalizedNote;
            }
            else
            {
                _logger?.Warning(
                    $"{NyxRaidCompanionMod.LogPrefix} Quest note limit ({MaxNotesPerProfile}) reached for profile '{normalizedProfileId}'. Ignoring new note for '{normalizedQuestId}'.");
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
            EnsureLoaded();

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
        if (map.Count == 0)
        {
            _document.Profiles.Remove(profileId);
        }
        else
        {
            _document.Profiles[profileId] = map;
        }

        JsonFileBackedStore.Save(ResolvePath(), _document, Sanitize);
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _document = JsonFileBackedStore.LoadOrDefault(
            ResolvePath(),
            new QuestNotesDocumentDto(),
            Sanitize,
            LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger?.Warning($"{NyxRaidCompanionMod.LogPrefix} Quest notes: {message}");

    private static QuestNotesDocumentDto? Sanitize(QuestNotesDocumentDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var normalizedProfiles = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (dto.Profiles is not null)
        {
            foreach (var (rawProfileId, rawNotes) in dto.Profiles)
            {
                if (string.IsNullOrWhiteSpace(rawProfileId))
                {
                    continue;
                }

                var normalizedMap = NormalizeProfileNotes(rawNotes);
                if (normalizedMap.Count > 0)
                {
                    normalizedProfiles[rawProfileId.Trim()] = normalizedMap;
                }
            }
        }

        return new QuestNotesDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            Profiles = normalizedProfiles,
        };
    }

    private static Dictionary<string, string> NormalizeProfileNotes(IReadOnlyDictionary<string, string>? source)
    {
        var target = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is null || source.Count == 0)
        {
            return target;
        }

        foreach (var (rawQuestId, rawNote) in source.OrderBy(static kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
        {
            var questId = rawQuestId?.Trim();
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            var normalizedNote = NormalizeNote(rawNote);
            if (normalizedNote is null)
            {
                continue;
            }

            target[questId] = normalizedNote;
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

    public sealed class QuestNotesDocumentDto
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("profiles")]
        public Dictionary<string, Dictionary<string, string>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
