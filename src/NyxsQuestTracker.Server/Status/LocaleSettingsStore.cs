using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;


/// <summary>
/// Persisted UI locale selection.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class LocaleSettingsStore
{
    private static readonly object Gate = new();
    private const string FileName = "locale.json";

    /// <summary>
    /// Loads locale settings from disk.
    /// </summary>
    public LocaleSettingsDto Get()
    {
        lock (Gate)
        {
            var path = GetPath();
            return JsonFileBackedStore.LoadOrDefault(path, LocaleSettingsDto.Default, Sanitize);
        }
    }

    /// <summary>
    /// Persists locale settings to disk.
    /// </summary>
    /// <param name="settings">Settings payload to save.</param>
    public void Save(LocaleSettingsDto settings)
    {
        lock (Gate)
        {
            var path = GetPath();
            JsonFileBackedStore.Save(path, settings, Sanitize);
        }
    }

    private static LocaleSettingsDto? Sanitize(LocaleSettingsDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var code = (dto.LocaleCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        return dto with { LocaleCode = code };
    }

    private static string GetPath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    /// <summary>
    /// Locale settings payload.
    /// </summary>
    /// <param name="LocaleCode">Selected locale code.</param>
    public sealed record LocaleSettingsDto(string LocaleCode)
    {
        /// <summary>Default locale settings payload.</summary>
        public static LocaleSettingsDto Default => new(LocaleCode: "en");
    }
}
