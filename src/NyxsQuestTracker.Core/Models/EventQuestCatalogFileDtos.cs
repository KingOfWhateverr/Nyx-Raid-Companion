using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Event quest catalog persisted on disk and loaded by server status providers.
/// </summary>
public sealed class EventQuestCatalogFileDto
{
    /// <summary>
    /// Schema version for this catalog file.
    /// </summary>
    public int Version { get; set; } = 2;

    /// <summary>
    /// Quest ids categorized as Halloween event quests.
    /// </summary>
    public List<string> HalloweenQuestIds { get; set; } = [];

    /// <summary>
    /// Quest ids categorized as Christmas event quests.
    /// </summary>
    public List<string> ChristmasQuestIds { get; set; } = [];

    /// <summary>
    /// Quest ids categorized as non-seasonal event quests.
    /// </summary>
    public List<string> GeneralQuestIds { get; set; } = [];

    /// <summary>
    /// Custom event bucket for curated quests (not sourced from SPT quest.json).
    /// </summary>
    public List<string> MortarStrikesQuestIds { get; set; } = [];
}

/// <summary>
/// Supported event quest categories used by filtering and visibility settings.
/// </summary>
public enum EventQuestCategory
{
    /// <summary>
    /// No event category.
    /// </summary>
    None = 0,

    /// <summary>
    /// Halloween event category.
    /// </summary>
    Halloween = 1,

    /// <summary>
    /// Christmas event category.
    /// </summary>
    Christmas = 2,

    /// <summary>
    /// General (non-seasonal) event category.
    /// </summary>
    General = 3,

    /// <summary>
    /// Mortar Strikes event category.
    /// </summary>
    MortarStrikes = 4
}
