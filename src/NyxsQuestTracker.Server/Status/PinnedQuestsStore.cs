using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class PinnedQuestsStore
{
    internal const int CurrentSchemaVersion = 1;
    internal const int MaxPinsPerProfile = 500;
    private const string FileName = "pins.json";

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly string? _customFilePath;

    private bool _loaded;
    private PinnedQuestsDocumentDto _document = new();

    public PinnedQuestsStore(ISptLogger<NyxsQuestTrackerMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal PinnedQuestsStore(ISptLogger<NyxsQuestTrackerMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public IReadOnlyList<string> GetPinnedQuestIds(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return Array.Empty<string>();
        }

        var normalizedProfileId = profileId.Trim();
        lock (_gate)
        {
            EnsureLoaded();
            return _document.ByProfileId.TryGetValue(normalizedProfileId, out var pins)
                ? pins
                : Array.Empty<string>();
        }
    }

    public IReadOnlyList<string> GetPinnedHideoutTargets(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return Array.Empty<string>();
        }

        var normalizedProfileId = profileId.Trim();
        lock (_gate)
        {
            EnsureLoaded();
            return _document.HideoutByProfileId.TryGetValue(normalizedProfileId, out var targets)
                ? targets
                : Array.Empty<string>();
        }
    }

    public IReadOnlyList<string> SetPinnedQuestIds(string? profileId, IEnumerable<string>? questIds)
        => UpdateProfilePins(
            profileId,
            updateQuests: true,
            questIds: questIds,
            updateHideout: false,
            hideoutTargets: null).PinnedQuestIds;

    public IReadOnlyList<string> SetPinnedHideoutTargets(string? profileId, IEnumerable<string>? targets)
        => UpdateProfilePins(
            profileId,
            updateQuests: false,
            questIds: null,
            updateHideout: true,
            hideoutTargets: targets).PinnedHideoutTargets;

    public (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets) SetAllPins(
        string? profileId,
        IEnumerable<string>? questIds,
        IEnumerable<string>? hideoutTargets)
        => UpdateProfilePins(
            profileId,
            updateQuests: true,
            questIds: questIds,
            updateHideout: true,
            hideoutTargets: hideoutTargets);

    private (IReadOnlyList<string> PinnedQuestIds, IReadOnlyList<string> PinnedHideoutTargets) UpdateProfilePins(
        string? profileId,
        bool updateQuests,
        IEnumerable<string>? questIds,
        bool updateHideout,
        IEnumerable<string>? hideoutTargets)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return (Array.Empty<string>(), Array.Empty<string>());
        }

        var normalizedProfileId = profileId.Trim();
        var normalizedQuests = updateQuests ? NormalizeQuestIds(questIds) : null;
        var normalizedHideout = updateHideout ? NormalizeHideoutTargets(hideoutTargets) : null;

        lock (_gate)
        {
            EnsureLoaded();

            var updatedQuestsMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.ByProfileId,
                StringComparer.OrdinalIgnoreCase);
            var updatedHideoutMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.HideoutByProfileId,
                StringComparer.OrdinalIgnoreCase);

            if (normalizedQuests is not null)
            {
                if (normalizedQuests.Count == 0)
                {
                    updatedQuestsMap.Remove(normalizedProfileId);
                }
                else
                {
                    updatedQuestsMap[normalizedProfileId] = normalizedQuests;
                }
            }

            if (normalizedHideout is not null)
            {
                if (normalizedHideout.Count == 0)
                {
                    updatedHideoutMap.Remove(normalizedProfileId);
                }
                else
                {
                    updatedHideoutMap[normalizedProfileId] = normalizedHideout;
                }
            }

            var updatedDoc = new PinnedQuestsDocumentDto
            {
                SchemaVersion = CurrentSchemaVersion,
                ByProfileId = updatedQuestsMap,
                HideoutByProfileId = updatedHideoutMap,
            };

            var path = ResolvePath();
            JsonFileBackedStore.Save(path, updatedDoc, Sanitize);
            _document = updatedDoc;

            var resultQuests = updatedQuestsMap.TryGetValue(normalizedProfileId, out var q)
                ? q
                : Array.Empty<string>();
            var resultHideout = updatedHideoutMap.TryGetValue(normalizedProfileId, out var h)
                ? h
                : Array.Empty<string>();
            return (resultQuests, resultHideout);
        }
    }

    internal static IReadOnlyList<string> NormalizeQuestIds(IEnumerable<string>? questIds)
    {
        if (questIds is null)
        {
            return Array.Empty<string>();
        }

        return questIds
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Select(static id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxPinsPerProfile)
            .ToArray();
    }

    internal static IReadOnlyList<string> NormalizeHideoutTargets(IEnumerable<string>? targets)
    {
        if (targets is null)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in targets)
        {
            if (!TryNormalizeHideoutTarget(raw, out var normalized))
            {
                continue;
            }

            if (seen.Add(normalized))
            {
                list.Add(normalized);
                if (list.Count >= MaxPinsPerProfile)
                {
                    break;
                }
            }
        }

        return list.ToArray();
    }

    private static bool TryNormalizeHideoutTarget(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        var colonIndex = trimmed.IndexOf(':');
        if (colonIndex <= 0 || colonIndex >= trimmed.Length - 1)
        {
            return false;
        }

        if (trimmed.IndexOf(':', colonIndex + 1) >= 0)
        {
            return false;
        }

        var areaPart = trimmed.AsSpan(0, colonIndex).Trim();
        var levelPart = trimmed.AsSpan(colonIndex + 1).Trim();
        if (!int.TryParse(areaPart, NumberStyles.None, CultureInfo.InvariantCulture, out var areaType)
            || !int.TryParse(levelPart, NumberStyles.None, CultureInfo.InvariantCulture, out var level))
        {
            return false;
        }

        if (areaType < 0 || level < 1)
        {
            return false;
        }

        normalized = $"{areaType.ToString(CultureInfo.InvariantCulture)}:{level.ToString(CultureInfo.InvariantCulture)}";
        return true;
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = ResolvePath();
        _document = JsonFileBackedStore.LoadOrDefault(
            path,
            new PinnedQuestsDocumentDto(),
            Sanitize,
            LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"[Nyx''s Quest Tracker] Pinned quests: {message}");

    private static PinnedQuestsDocumentDto? Sanitize(PinnedQuestsDocumentDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        return new PinnedQuestsDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            ByProfileId = SanitizeProfileMap(dto.ByProfileId, NormalizeQuestIds),
            HideoutByProfileId = SanitizeProfileMap(dto.HideoutByProfileId, NormalizeHideoutTargets),
        };
    }

    private static Dictionary<string, IReadOnlyList<string>> SanitizeProfileMap(
        Dictionary<string, IReadOnlyList<string>>? source,
        Func<IEnumerable<string>?, IReadOnlyList<string>> normalizer)
    {
        var normalizedMap = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return normalizedMap;
        }

        foreach (var (rawProfileId, rawValues) in source)
        {
            if (string.IsNullOrWhiteSpace(rawProfileId))
            {
                continue;
            }

            var pins = normalizer(rawValues);
            if (pins.Count > 0)
            {
                normalizedMap[rawProfileId.Trim()] = pins;
            }
        }

        return normalizedMap;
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

    public sealed class PinnedQuestsDocumentDto
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("byProfileId")]
        public Dictionary<string, IReadOnlyList<string>> ByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("hideoutByProfileId")]
        public Dictionary<string, IReadOnlyList<string>> HideoutByProfileId { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
