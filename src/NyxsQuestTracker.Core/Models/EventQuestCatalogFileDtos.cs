using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed class EventQuestCatalogFileDto
{
    public int Version { get; set; } = QuestBoardVersions.Schemas.EventQuestsCatalog;
    public List<EventQuestAdditionalGateDto> AdditionalGates { get; set; } = [];
    public Dictionary<string, string> ChainCategoryOverrides { get; set; } = [];

    // Version 2 compatibility. These fields are read as category hints and are never
    // written into a version 3 catalog.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? HalloweenQuestIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ChristmasQuestIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? GeneralQuestIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? MortarStrikesQuestIds { get; set; }
}

public sealed class EventQuestAdditionalGateDto
{
    public string QuestId { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
}
