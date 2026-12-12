using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Items;

[Injectable(InjectionType.Singleton)]
public sealed class QuestKeyCatalog
{
    private const string KeysRelativePath = "Assets/quest-keys.json";

    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly IReadOnlyList<QuestKeyFileEntryDto> s_emptyEntries = Array.Empty<QuestKeyFileEntryDto>();
    private static readonly IReadOnlyList<QuestKeyRequirementDto> s_emptyRequirements = Array.Empty<QuestKeyRequirementDto>();

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod>? _logger;
    private readonly string? _customFilePath;
    private KeySnapshot? _snapshot;

    public QuestKeyCatalog(ISptLogger<NyxsQuestTrackerMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal QuestKeyCatalog(ISptLogger<NyxsQuestTrackerMod>? logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    private QuestKeyCatalog(KeySnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    internal static QuestKeyCatalog CreateForTests(QuestKeyFileDto? dto)
        => new(BuildSnapshot(dto));

    public IReadOnlyList<QuestKeyFileEntryDto> GetEntriesForQuest(string? questId)
    {
        var normalizedQuestId = questId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedQuestId))
        {
            return s_emptyEntries;
        }

        return EnsureLoaded().QuestsById.TryGetValue(normalizedQuestId, out var entries)
            ? entries
            : s_emptyEntries;
    }

    public IReadOnlyList<QuestKeyRequirementDto> GetRequirementsForQuest(
        string? questId,
        SptDisplayNameResolver? displayNameResolver = null)
    {
        var entries = GetEntriesForQuest(questId);
        if (entries.Count == 0)
        {
            return s_emptyRequirements;
        }

        var result = new List<QuestKeyRequirementDto>(entries.Count);
        foreach (var entry in entries)
        {
            var resolvedLabel = displayNameResolver?.ItemNameOrTpl(entry.Tpl);
            var label = string.IsNullOrWhiteSpace(resolvedLabel) ? entry.Tpl : resolvedLabel;
            result.Add(new QuestKeyRequirementDto(
                TemplateId: entry.Tpl,
                Label: label,
                MapId: entry.MapId,
                Room: entry.Room,
                Optional: entry.Optional));
        }

        return result;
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
            _logger?.Warning($"[Nyx's Quest Tracker] Quest keys file not found at '{path ?? KeysRelativePath}'. Using empty quest key catalog.");
            return KeySnapshot.Empty;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<QuestKeyFileDto>(json, s_jsonOptions);
            if (dto is not null && dto.Version > QuestBoardVersions.Schemas.QuestKeys)
            {
                _logger?.Warning(
                    $"[Nyx's Quest Tracker] Quest keys file '{path}' declares version {dto.Version}, which is newer than supported version {QuestBoardVersions.Schemas.QuestKeys}. Loading best-effort.");
            }

            return BuildSnapshot(dto);
        }
        catch (Exception ex)
        {
            _logger?.Warning($"[Nyx's Quest Tracker] Failed to load '{path}': {ex.Message}. Using empty quest key catalog.");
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

    private static KeySnapshot BuildSnapshot(QuestKeyFileDto? dto)
    {
        if (dto?.Quests is null || dto.Quests.Count == 0)
        {
            return KeySnapshot.Empty;
        }

        var byQuest = new Dictionary<string, IReadOnlyList<QuestKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase);
        var allTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawQuestId, rawEntries) in dto.Quests)
        {
            var questId = rawQuestId?.Trim();
            if (string.IsNullOrWhiteSpace(questId) || rawEntries is null || rawEntries.Count == 0)
            {
                continue;
            }

            var normalizedEntries = new List<QuestKeyFileEntryDto>(rawEntries.Count);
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

                normalizedEntries.Add(new QuestKeyFileEntryDto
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
                byQuest[questId] = normalizedEntries;
            }
        }

        return new KeySnapshot(
            byQuest,
            allTpls.ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }

    private sealed record KeySnapshot(
        IReadOnlyDictionary<string, IReadOnlyList<QuestKeyFileEntryDto>> QuestsById,
        FrozenSet<string> AllKeyTemplateIds)
    {
        public static KeySnapshot Empty { get; } = new(
            new Dictionary<string, IReadOnlyList<QuestKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase),
            Array.Empty<string>().ToFrozenSet(StringComparer.OrdinalIgnoreCase));
    }
}
