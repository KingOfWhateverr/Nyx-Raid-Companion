using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;


[Injectable(InjectionType.Singleton)]
public sealed class SelectedProfileStore
{
    private static readonly object Gate = new();
    private const string FileName = "profile-selection.json";

    private bool _loaded;
    private string? _selectedProfileId;

    public string? TryGetSelectedProfileId()
    {
        lock (Gate)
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

        lock (Gate)
        {
            EnsureLoaded();

            var normalized = profileId.Trim();
            _selectedProfileId = normalized;

            var path = GetPath();
            var dto = new SelectionDto { ProfileId = normalized };
            JsonFileBackedStore.Save(path, dto, Sanitize);
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = GetPath();
        var dto = JsonFileBackedStore.TryLoad<SelectionDto>(path, Sanitize);
        var id = dto?.ProfileId;
        _selectedProfileId = string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        _loaded = true;
    }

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
