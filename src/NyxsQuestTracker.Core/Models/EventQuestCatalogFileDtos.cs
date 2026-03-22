using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Event quest catalog persisted on disk and loaded by server status providers.
/// </summary>
public sealed class EventQuestCatalogFileDto
{
    public int Version { get; set; } = 2;
    public List<string> HalloweenQuestIds { get; set; } = [];
    public List<string> ChristmasQuestIds { get; set; } = [];
    public List<string> GeneralQuestIds { get; set; } = [];

    /// <summary>
    /// Curated bucket for quests not sourced directly from SPT quest.json.
    /// </summary>
    public List<string> MortarStrikesQuestIds { get; set; } = [];
}

/// <summary>
/// Supported event quest categories used by filtering and visibility settings.
/// </summary>
public enum EventQuestCategory
{
    None = 0,
    Halloween = 1,
    Christmas = 2,
    General = 3,
    MortarStrikes = 4
}
