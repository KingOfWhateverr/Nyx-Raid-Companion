using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

#pragma warning disable CS1591

[Injectable]
public sealed class SelectedProfileStore
{
    private static readonly object Gate = new();
    private const string FileName = "profile-selection.json";

    public string? TryGetSelectedProfileId()
    {
        lock (Gate)
        {
            var path = GetPath();
            var dto = JsonFileBackedStore.TryLoad<SelectionDto>(path, Sanitize);
            var id = dto?.ProfileId;
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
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
            var path = GetPath();
            var dto = new SelectionDto { ProfileId = profileId.Trim() };
            JsonFileBackedStore.Save(path, dto, Sanitize);
        }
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

#pragma warning restore CS1591
