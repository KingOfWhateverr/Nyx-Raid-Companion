using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestVisibilityStore
{
    private static readonly object Gate = new();
    private const string FileName = "quest-visibility.json";

    private bool _loaded;
    private QuestVisibilitySettingsDto _settings = QuestVisibilitySettingsDto.Default;

    public QuestVisibilitySettingsDto Get()
    {
        lock (Gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(QuestVisibilitySettingsDto settings)
    {
        lock (Gate)
        {
            EnsureLoaded();
            _settings = settings;

            var path = GetPath();
            JsonFileBackedStore.Save(path, _settings);
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = GetPath();
        _settings = JsonFileBackedStore.LoadOrDefault(path, QuestVisibilitySettingsDto.Default);
        _loaded = true;
    }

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
