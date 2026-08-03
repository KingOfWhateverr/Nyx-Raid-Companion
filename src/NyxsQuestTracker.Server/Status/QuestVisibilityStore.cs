using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestVisibilityStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private const string FileName = "quest-visibility.json";

    private bool _loaded;
    private QuestVisibilitySettingsDto _settings = QuestVisibilitySettingsDto.Default;

    public QuestVisibilityStore(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public QuestVisibilitySettingsDto Get()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(QuestVisibilitySettingsDto settings)
    {
        lock (_gate)
        {
            EnsureLoaded();
            var path = GetPath();
            JsonFileBackedStore.Save(path, settings);
            _settings = settings;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = GetPath();
        _settings = JsonFileBackedStore.LoadOrDefault(
            path,
            QuestVisibilitySettingsDto.Default,
            reportFailure: LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"[Nyx''s Quest Tracker] Quest visibility settings: {message}");

    private static string GetPath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record QuestVisibilitySettingsDto(
        bool ShowAllEventQuests,
        bool ShowChristmasEventQuests,
        bool ShowHalloweenEventQuests,
        bool ShowMortarStrikesEventQuests,
        bool ShowArenaQuests)
    {
        public static QuestVisibilitySettingsDto Default => new(
            ShowAllEventQuests: true,
            ShowChristmasEventQuests: true,
            ShowHalloweenEventQuests: true,
            ShowMortarStrikesEventQuests: false,
            ShowArenaQuests: true);
    }
}
