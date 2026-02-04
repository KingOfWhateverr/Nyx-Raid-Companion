using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

#pragma warning disable CS1591

/// <summary>
/// Persisted UI locale selection.
/// </summary>
[Injectable]
public sealed class LocaleSettingsStore
{
    private static readonly object Gate = new();
    private const string FileName = "locale.json";

    public LocaleSettingsDto Get()
    {
        lock (Gate)
        {
            var path = GetPath();
            return JsonFileBackedStore.LoadOrDefault(path, LocaleSettingsDto.Default, Sanitize);
        }
    }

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

    public sealed record LocaleSettingsDto(string LocaleCode)
    {
        public static LocaleSettingsDto Default => new(LocaleCode: "en");
    }
}
