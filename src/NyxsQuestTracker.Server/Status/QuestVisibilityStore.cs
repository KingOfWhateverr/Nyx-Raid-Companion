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

    public QuestVisibilitySettingsDto Get()
    {
        lock (Gate)
        {
            var path = GetPath();
            return JsonFileBackedStore.LoadOrDefault(path, QuestVisibilitySettingsDto.Default);
        }
    }

    public void Save(QuestVisibilitySettingsDto settings)
    {
        lock (Gate)
        {
            var path = GetPath();
            JsonFileBackedStore.Save(path, settings);
        }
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
