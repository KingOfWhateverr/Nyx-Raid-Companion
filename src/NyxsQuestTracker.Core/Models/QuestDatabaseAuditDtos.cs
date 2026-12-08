using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record QuestDatabaseAuditReportDto(
    [property: JsonPropertyName("databasePath")] string DatabasePath,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("questCount")] int QuestCount,
    [property: JsonPropertyName("concreteMapCount")] int ConcreteMapCount,
    [property: JsonPropertyName("autoDerivedZoneCount")] int AutoDerivedZoneCount,
    [property: JsonPropertyName("mergedZoneCount")] int MergedZoneCount,
    [property: JsonPropertyName("unresolvedZoneCount")] int UnresolvedZoneCount,
    [property: JsonPropertyName("unknownConditionTypes")] IReadOnlyDictionary<string, int> UnknownConditionTypes,
    [property: JsonPropertyName("conditionDataErrors")] IReadOnlyList<QuestAuditConditionErrorDto> ConditionDataErrors,
    [property: JsonPropertyName("unknownRewardTypes")] IReadOnlyDictionary<string, int> UnknownRewardTypes,
    [property: JsonPropertyName("unresolvedZones")] IReadOnlyList<QuestAuditUnresolvedZoneDto> UnresolvedZones,
    [property: JsonPropertyName("addedQuestIds")] IReadOnlyList<string> AddedQuestIds,
    [property: JsonPropertyName("removedQuestIds")] IReadOnlyList<string> RemovedQuestIds,
    [property: JsonPropertyName("unclassifiedEventCandidates")] IReadOnlyList<QuestAuditEventCandidateDto> UnclassifiedEventCandidates
);

public sealed record QuestAuditConditionErrorDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("conditionType")] string? ConditionType,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("message")] string Message
);

public sealed record QuestAuditUnresolvedZoneDto(
    [property: JsonPropertyName("zoneId")] string ZoneId,
    [property: JsonPropertyName("zoneType")] string ZoneType,
    [property: JsonPropertyName("isQuestItem")] bool IsQuestItem,
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("conditionId")] string ConditionId
);

public sealed record QuestAuditEventCandidateDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("reason")] string Reason
);

public sealed record QuestDatabaseAuditResult(
    QuestDatabaseAuditReportDto Report,
    QuestZoneCatalogFileDto AutoDerivedCatalog,
    QuestZoneCatalogFileDto MergedCatalog
);
