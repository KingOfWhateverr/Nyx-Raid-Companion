using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;


[Injectable(InjectionType.Singleton)]
public sealed class LocaleSettingsStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private const string FileName = "locale.json";

    private bool _loaded;
    private LocaleSettingsDto _settings = LocaleSettingsDto.Default;

    public LocaleSettingsStore(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public LocaleSettingsDto Get()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(LocaleSettingsDto settings)
    {
        lock (_gate)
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
        _settings = JsonFileBackedStore.LoadOrDefault(path, LocaleSettingsDto.Default, Sanitize, LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"[Nyx''s Quest Tracker] Locale settings: {message}");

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
