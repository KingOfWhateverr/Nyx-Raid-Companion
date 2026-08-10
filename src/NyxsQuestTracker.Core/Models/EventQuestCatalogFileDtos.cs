using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

public sealed class EventQuestCatalogFileDto
{
    public int Version { get; set; } = 2;
    public List<string> HalloweenQuestIds { get; set; } = [];
    public List<string> ChristmasQuestIds { get; set; } = [];
    public List<string> GeneralQuestIds { get; set; } = [];

    // Curated bucket for quests that do not come from SPT's injected event quest config.
    public List<string> MortarStrikesQuestIds { get; set; } = [];
}

public enum EventQuestCategory
{
    None = 0,
    Halloween = 1,
    Christmas = 2,
    General = 3,
    MortarStrikes = 4
}
