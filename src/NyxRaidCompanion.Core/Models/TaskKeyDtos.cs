using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskKeyFileDto
{
    private readonly Dictionary<string, List<TaskKeyFileEntryDto>>? _tasks;
    private readonly Dictionary<string, List<TaskKeyFileEntryDto>> _legacyTasks = new();

    [JsonPropertyName("version")]
    public int Version { get; init; } = RaidBoardVersions.Schemas.TaskKeys;

    [JsonPropertyName("tasks")]
    public Dictionary<string, List<TaskKeyFileEntryDto>> Tasks
    {
        get => _tasks ?? _legacyTasks;
        init => _tasks = value;
    }

    [JsonPropertyName("quests")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, List<TaskKeyFileEntryDto>>? LegacyTasks
    {
        get => null;
        init => _legacyTasks = value ?? new();
    }
}

public sealed record TaskKeyFileEntryDto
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

public sealed record TaskKeyRequirementDto(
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
