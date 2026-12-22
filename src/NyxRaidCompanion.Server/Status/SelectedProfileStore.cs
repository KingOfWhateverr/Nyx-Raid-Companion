using System;
using System.IO;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;


[Injectable(InjectionType.Singleton)]
public sealed class SelectedProfileStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private const string FileName = "profile-selection.json";

    private bool _loaded;
    private long _retryAfter;
    private string? _selectedProfileId;

    public SelectedProfileStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal SelectedProfileStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    private readonly string? _customFilePath;

    public string? TryGetSelectedProfileId()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _selectedProfileId;
        }
    }

    internal void WarnSaveFailure(IOException error)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Could not persist automatic profile selection: {error.Message}");

    public void SaveSelectedProfileId(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);

            var normalized = profileId.Trim();
            var path = ResolvePath();
            var dto = new SelectionDto
            {
                SchemaVersion = RaidBoardVersions.Schemas.ProfileSelection,
                ProfileId = normalized
            };
            JsonFileBackedStore.Save(path, dto, Sanitize);
            _selectedProfileId = normalized;
            _loaded = true;
        }
    }

    private void EnsureLoaded(bool forWrite = false)
    {
        if (!forWrite && (_loaded || Environment.TickCount64 < _retryAfter))
        {
            return;
        }

        var path = ResolvePath();
        var result = JsonFileBackedStore.Load<SelectionDto>(
            path, RaidBoardVersions.Schemas.ProfileSelection, Sanitize, LogLoadFailure);
        _retryAfter = result.CanCache ? 0 : Environment.TickCount64 + 5000;
        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _selectedProfileId = result.Value?.ProfileId;
        }
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Profile selection: {message}");

    private static SelectionDto? Sanitize(SelectionDto? dto)
    {
        var id = dto?.ProfileId;
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return new SelectionDto
        {
            SchemaVersion = RaidBoardVersions.Schemas.ProfileSelection,
            ProfileId = id.Trim()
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

    private sealed class SelectionDto
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = RaidBoardVersions.Schemas.ProfileSelection;

        public string? ProfileId { get; set; }
    }
}
