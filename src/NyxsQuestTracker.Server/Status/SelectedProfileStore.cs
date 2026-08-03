using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;


[Injectable(InjectionType.Singleton)]
public sealed class SelectedProfileStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private const string FileName = "profile-selection.json";

    private bool _loaded;
    private string? _selectedProfileId;

    public SelectedProfileStore(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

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
            var path = GetPath();
            var dto = new SelectionDto { ProfileId = normalized };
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

        var path = GetPath();
        var dto = JsonFileBackedStore.TryLoad<SelectionDto>(path, Sanitize, LogLoadFailure);
        var id = dto?.ProfileId;
        _selectedProfileId = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"[Nyx''s Quest Tracker] Profile selection: {message}");

    private static SelectionDto? Sanitize(SelectionDto? dto)
    {
        var id = dto?.ProfileId;
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return new SelectionDto { ProfileId = id.Trim() };
    }

    private static string GetPath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    private sealed class SelectionDto
    {
        public string? ProfileId { get; set; }
    }
}
