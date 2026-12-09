using System;
using System.Collections.Generic;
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

    public IReadOnlyList<string> SetPinnedQuestIds(string? profileId, IEnumerable<string>? questIds)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return Array.Empty<string>();
        }

        var normalizedProfileId = profileId.Trim();
        var normalizedPins = NormalizeQuestIds(questIds);

        lock (_gate)
        {
            EnsureLoaded();

            var updatedMap = new Dictionary<string, IReadOnlyList<string>>(
                _document.ByProfileId,
                StringComparer.OrdinalIgnoreCase);

            if (normalizedPins.Count == 0)
            {
                updatedMap.Remove(normalizedProfileId);
            }
            else
            {
                updatedMap[normalizedProfileId] = normalizedPins;
            }

            var updatedDoc = new PinnedQuestsDocumentDto
            {
                SchemaVersion = CurrentSchemaVersion,
                ByProfileId = updatedMap,
            };

            var path = ResolvePath();
            JsonFileBackedStore.Save(path, updatedDoc, Sanitize);
            _document = updatedDoc;
            return normalizedPins;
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

        var normalizedMap = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (dto.ByProfileId is not null)
        {
            foreach (var (rawProfileId, rawQuestIds) in dto.ByProfileId)
            {
                if (string.IsNullOrWhiteSpace(rawProfileId))
                {
                    continue;
                }

                var pins = NormalizeQuestIds(rawQuestIds);
                if (pins.Count > 0)
                {
                    normalizedMap[rawProfileId.Trim()] = pins;
                }
            }
        }

        return new PinnedQuestsDocumentDto
        {
            SchemaVersion = CurrentSchemaVersion,
            ByProfileId = normalizedMap,
        };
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
    }
}
