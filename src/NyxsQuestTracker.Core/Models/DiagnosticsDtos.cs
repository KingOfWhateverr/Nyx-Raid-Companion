using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record ConditionDiagnosticsResponseDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("mapCatalog")] MapCatalogDiagnosticsDto MapCatalog,
    [property: JsonPropertyName("conditionTypes")] IReadOnlyList<ConditionTypeDiagnosticsDto> ConditionTypes,
    [property: JsonPropertyName("unknownConditionTypes")] IReadOnlyDictionary<string, int> UnknownConditionTypes,
    [property: JsonPropertyName("mapResolutionStats")] MapResolutionStatsDto MapResolutionStats
);

public sealed record MinLevelDiagnosticsResponseDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("maxValidLevel")] int MaxValidLevel,
    [property: JsonPropertyName("invalidExtractedCount")] int InvalidExtractedCount,
    [property: JsonPropertyName("invalidExtracted")] IReadOnlyList<MinLevelAnomalyDto> InvalidExtracted
);

public sealed record MinLevelAnomalyDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("extractedLevel")] int ExtractedLevel
);

public sealed record MapCatalogDiagnosticsDto(
    [property: JsonPropertyName("catalogAvailable")] bool CatalogAvailable,
    [property: JsonPropertyName("locationsDirectory")] string? LocationsDirectory,
    [property: JsonPropertyName("mapCount")] int MapCount,
    [property: JsonPropertyName("probedLocationsDirectories")] IReadOnlyList<string>? ProbedLocationsDirectories = null,
    [property: JsonPropertyName("sptInstallRoot")] string? SptInstallRoot = null,
    [property: JsonPropertyName("sptServerRoot")] string? SptServerRoot = null,
    [property: JsonPropertyName("searchStarts")] IReadOnlyList<string>? SearchStarts = null,
    [property: JsonPropertyName("locationFileCount")] int? LocationFileCount = null,
    [property: JsonPropertyName("canonicalMapResolvedCount")] int? CanonicalMapResolvedCount = null,
    [property: JsonPropertyName("canonicalMapUnresolvedCount")] int? CanonicalMapUnresolvedCount = null,
    [property: JsonPropertyName("aliasCount")] int? AliasCount = null
);

public sealed record ConditionTypeDiagnosticsDto(
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("keys")] IReadOnlyList<string> Keys,
    [property: JsonPropertyName("propertyKinds")] IReadOnlyDictionary<string, IReadOnlyList<string>> PropertyKinds,
    [property: JsonPropertyName("exampleJson")] string? ExampleJson
);

public sealed record MapResolutionStatsDto(
    [property: JsonPropertyName("resolvedLeafCount")] int ResolvedLeafCount,
    [property: JsonPropertyName("unresolvedLeafCount")] int UnresolvedLeafCount,
    [property: JsonPropertyName("resolvedByLocationIdCount")] int ResolvedByLocationIdCount,
    [property: JsonPropertyName("resolvedByZoneIdCount")] int ResolvedByZoneIdCount,
    [property: JsonPropertyName("resolvedByAliasCount")] int ResolvedByAliasCount,
    [property: JsonPropertyName("resolvedByTargetCount")] int ResolvedByTargetCount,
    [property: JsonPropertyName("topUnresolvedZoneIds")] IReadOnlyList<KeyValuePair<string, int>> TopUnresolvedZoneIds,
    [property: JsonPropertyName("topUnresolvedLocationIds")] IReadOnlyList<KeyValuePair<string, int>> TopUnresolvedLocationIds
);
