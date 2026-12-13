using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed class EventTaskCatalogFileDto
{
    public int Version { get; set; } = RaidBoardVersions.Schemas.EventTasksCatalog;
    public List<EventTaskAdditionalGateDto> AdditionalGates { get; set; } = [];
    public Dictionary<string, string> ChainCategoryOverrides { get; set; } = [];

    // Version 2 compatibility. These fields are read as category hints and are never
    // written into a version 3 catalog.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? HalloweenTaskIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ChristmasTaskIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? GeneralTaskIds { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? MortarStrikesTaskIds { get; set; }

    [JsonPropertyName("halloweenQuestIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LegacyHalloweenIds { get => null; set => HalloweenTaskIds ??= value; }

    [JsonPropertyName("christmasQuestIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LegacyChristmasIds { get => null; set => ChristmasTaskIds ??= value; }

    [JsonPropertyName("generalQuestIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LegacyGeneralIds { get => null; set => GeneralTaskIds ??= value; }

    [JsonPropertyName("mortarStrikesQuestIds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? LegacyMortarStrikesIds { get => null; set => MortarStrikesTaskIds ??= value; }
}

public sealed class EventTaskAdditionalGateDto
{
    private string? _taskId;
    private string? _legacyId;

    public string TaskId
    {
        get => _taskId ?? _legacyId ?? string.Empty;
        set => _taskId = value;
    }

    [JsonPropertyName("questId")]
    public string? LegacyId { set => _legacyId = value; }

    public string Category { get; set; } = string.Empty;
}
