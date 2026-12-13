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

    public void SaveSelectedProfileId(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return;
        }

        lock (_gate)
        {
            EnsureLoaded();

            var normalized = profileId.Trim();
            var path = ResolvePath();
            var dto = new SelectionDto
            {
                SchemaVersion = RaidBoardVersions.Schemas.ProfileSelection,
                ProfileId = normalized
            };
            JsonFileBackedStore.Save(path, dto, Sanitize);
            _selectedProfileId = normalized;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = ResolvePath();
        var dto = JsonFileBackedStore.TryLoad<SelectionDto>(path, Sanitize, LogLoadFailure);
        var id = dto?.ProfileId;
        _selectedProfileId = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        _loaded = true;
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
