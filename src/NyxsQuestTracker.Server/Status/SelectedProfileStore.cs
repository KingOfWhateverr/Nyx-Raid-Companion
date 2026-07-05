using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;


/// <summary>
/// Persists the selected profile id for API/UI calls.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SelectedProfileStore
{
    private static readonly object Gate = new();
    private const string FileName = "profile-selection.json";

    /// <summary>
    /// Gets the currently selected profile id when available.
    /// </summary>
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

    /// <summary>
    /// Saves the selected profile id.
    /// </summary>
    /// <param name="profileId">Profile id to persist.</param>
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

