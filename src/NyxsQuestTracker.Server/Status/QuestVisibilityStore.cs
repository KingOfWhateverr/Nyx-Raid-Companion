using System;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;


/// <summary>
/// Persists quest visibility settings used by status endpoints.
/// </summary>
[Injectable]
public sealed class QuestVisibilityStore
{
    private static readonly object Gate = new();
    private const string FileName = "quest-visibility.json";

    /// <summary>
    /// Loads quest visibility settings.
    /// </summary>
    public QuestVisibilitySettingsDto Get()
    {
        lock (Gate)
        {
            var path = GetPath();
            return JsonFileBackedStore.LoadOrDefault(path, QuestVisibilitySettingsDto.Default);
        }
    }

    /// <summary>
    /// Saves quest visibility settings.
    /// </summary>
    /// <param name="settings">Settings payload to persist.</param>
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

    /// <summary>
    /// Quest visibility settings payload.
    /// </summary>
    /// <param name="ShowAllEventQuests">Show all event quests.</param>
    /// <param name="ShowChristmasEventQuests">Show Christmas event quests.</param>
    /// <param name="ShowHalloweenEventQuests">Show Halloween event quests.</param>
    /// <param name="ShowMortarStrikesEventQuests">Show Mortar Strikes event quests.</param>
    /// <param name="ShowArenaQuests">Show Arena quests.</param>
    public sealed record QuestVisibilitySettingsDto(
        bool ShowAllEventQuests,
        bool ShowChristmasEventQuests,
        bool ShowHalloweenEventQuests,
        bool ShowMortarStrikesEventQuests,
        bool ShowArenaQuests)
    {
        /// <summary>Default visibility settings payload.</summary>
        public static QuestVisibilitySettingsDto Default => new(
            ShowAllEventQuests: true,
            ShowChristmasEventQuests: true,
            ShowHalloweenEventQuests: true,
            ShowMortarStrikesEventQuests: false,
            ShowArenaQuests: true);
    }
}
