using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record QuestKeyFileDto
{
    [JsonPropertyName("version")]
    public int Version { get; init; } = QuestBoardVersions.Schemas.QuestKeys;

    [JsonPropertyName("quests")]
    public Dictionary<string, List<QuestKeyFileEntryDto>> Quests { get; init; } = new();
}

public sealed record QuestKeyFileEntryDto
{
    [JsonPropertyName("tpl")]
    public string Tpl { get; init; } = string.Empty;

    [JsonPropertyName("mapId")]
    public string MapId { get; init; } = string.Empty;

    [JsonPropertyName("room")]
    public string Room { get; init; } = string.Empty;

    [JsonPropertyName("optional")]
    public bool Optional { get; init; }
}

public sealed record QuestKeyRequirementDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("mapId")] string MapId,
    [property: JsonPropertyName("room")] string Room,
    [property: JsonPropertyName("optional"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Optional = false);

public sealed record OwnedKeyStatusDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("inPouchCount")] int InPouchCount,
    [property: JsonPropertyName("inStashCount")] int InStashCount,
    [property: JsonPropertyName("carriedCount")] int CarriedCount,
    [property: JsonPropertyName("remainingUses"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemainingUses = null,
    [property: JsonPropertyName("maxUses"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaxUses = null);
