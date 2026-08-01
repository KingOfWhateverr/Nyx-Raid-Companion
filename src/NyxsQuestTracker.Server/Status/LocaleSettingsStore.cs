using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;


[Injectable(InjectionType.Singleton)]
public sealed class LocaleSettingsStore
{
    private static readonly object Gate = new();
    private const string FileName = "locale.json";

    private bool _loaded;
    private LocaleSettingsDto _settings = LocaleSettingsDto.Default;

    public LocaleSettingsDto Get()
    {
        lock (Gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(LocaleSettingsDto settings)
    {
        lock (Gate)
        {
            EnsureLoaded();
            var sanitized = Sanitize(settings) ?? LocaleSettingsDto.Default;
            var path = GetPath();
            JsonFileBackedStore.Save(path, sanitized, Sanitize);
            _settings = sanitized;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = GetPath();
        _settings = JsonFileBackedStore.LoadOrDefault(path, LocaleSettingsDto.Default, Sanitize);
        _loaded = true;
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
