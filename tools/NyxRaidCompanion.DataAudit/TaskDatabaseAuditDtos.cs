using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.DataAudit;

public sealed record TaskDatabaseAuditReportDto(
    [property: JsonPropertyName("databasePath")] string DatabasePath,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("taskCount")] int TaskCount,
    [property: JsonPropertyName("concreteMapCount")] int ConcreteMapCount,
    [property: JsonPropertyName("extractSignalCount")] int ExtractSignalCount,
    [property: JsonPropertyName("bossSignalCount")] int BossSignalCount,
    [property: JsonPropertyName("taskItemSignalCount")] int TaskItemSignalCount,
    [property: JsonPropertyName("overrideEntryCount")] int OverrideEntryCount,
    [property: JsonPropertyName("unresolvedZoneCount")] int UnresolvedZoneCount,
    [property: JsonPropertyName("unknownConditionTypes")] IReadOnlyDictionary<string, int> UnknownConditionTypes,
    [property: JsonPropertyName("conditionDataErrors")] IReadOnlyList<TaskAuditConditionErrorDto> ConditionDataErrors,
    [property: JsonPropertyName("unknownRewardTypes")] IReadOnlyDictionary<string, int> UnknownRewardTypes,
    [property: JsonPropertyName("unresolvedZones")] IReadOnlyList<TaskAuditUnresolvedZoneDto> UnresolvedZones,
    [property: JsonPropertyName("unclassifiedEventCandidates")] IReadOnlyList<TaskAuditEventCandidateDto> UnclassifiedEventCandidates
)
{
    public TaskAuditResolutionDto SideTasks { get; init; } = new(0, 0, 0, 0);
    public TaskAuditResolutionDto Storyline { get; init; } = new(0, 0, 0, 0);
    public IReadOnlyDictionary<string, int> IntegrityCounts { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<string> IntegrityIssues { get; init; } = [];

    [JsonPropertyName("warnings")]
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record TaskAuditResolutionDto(int Tasks, int Zones, int Items, int Extracts);

public sealed record TaskAuditConditionErrorDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskName")] string TaskName,
    [property: JsonPropertyName("conditionType")] string? ConditionType,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("message")] string Message
);

public sealed record TaskAuditUnresolvedZoneDto(
    [property: JsonPropertyName("zoneId")] string ZoneId,
    [property: JsonPropertyName("zoneType")] string ZoneType,
    [property: JsonPropertyName("isTaskItem")] bool IsTaskItem,
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskName")] string TaskName,
    [property: JsonPropertyName("conditionId")] string ConditionId
)
{
    public bool IsStoryline { get; init; }
}

public sealed record TaskAuditEventCandidateDto(
    [property: JsonPropertyName("taskId")] string TaskId,
    [property: JsonPropertyName("taskName")] string TaskName,
    [property: JsonPropertyName("reason")] string Reason
);

public sealed record TaskAuditLocationSignalsDto(
    IReadOnlyDictionary<string, IReadOnlyList<string>> ExtractToMaps,
    IReadOnlyDictionary<string, IReadOnlyList<string>> BossRoleToMaps,
    IReadOnlyDictionary<string, IReadOnlyList<string>> TaskItemTplToMaps
);

public sealed record TaskDatabaseAuditResult(
    TaskDatabaseAuditReportDto Report,
    TaskAuditLocationSignalsDto LocationSignals
);
