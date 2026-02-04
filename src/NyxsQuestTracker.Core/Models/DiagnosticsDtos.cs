using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Response returned by <c>/questboard/api/debug/conditions</c>.
/// </summary>
public sealed record ConditionDiagnosticsResponseDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("mapCatalog")] MapCatalogDiagnosticsDto MapCatalog,
    [property: JsonPropertyName("conditionTypes")] IReadOnlyList<ConditionTypeDiagnosticsDto> ConditionTypes,
    [property: JsonPropertyName("unknownConditionTypes")] IReadOnlyDictionary<string, int> UnknownConditionTypes,
    [property: JsonPropertyName("mapResolutionStats")] MapResolutionStatsDto MapResolutionStats
);

/// <summary>
/// Response returned by <c>/questboard/api/debug/min-levels</c>.
/// </summary>
public sealed record MinLevelDiagnosticsResponseDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("maxValidLevel")] int MaxValidLevel,
    [property: JsonPropertyName("invalidExtractedCount")] int InvalidExtractedCount,
    [property: JsonPropertyName("invalidExtracted")] IReadOnlyList<MinLevelAnomalyDto> InvalidExtracted
);

/// <summary>
/// Captures a quest min-level value extracted from DB conditions that is outside the expected range.
/// </summary>
public sealed record MinLevelAnomalyDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("extractedLevel")] int ExtractedLevel
);

/// <summary>
/// High-level map catalog stats.
/// </summary>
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

/// <summary>
/// Diagnostics for one condition type.
/// </summary>
public sealed record ConditionTypeDiagnosticsDto(
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("keys")] IReadOnlyList<string> Keys,
    [property: JsonPropertyName("propertyKinds")] IReadOnlyDictionary<string, IReadOnlyList<string>> PropertyKinds,
    [property: JsonPropertyName("exampleJson")] string? ExampleJson
);

/// <summary>
/// Aggregate map resolution stats across all flattened objective leaves.
/// </summary>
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

/// <summary>
/// Response returned by <c>/questboard/api/debug/quest</c>.
/// </summary>
public sealed record QuestDiagnosticsResponseDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("traderId")] string? TraderId,
    [property: JsonPropertyName("objectiveRootCount")] int ObjectiveRootCount,
    [property: JsonPropertyName("objectiveLeafCount")] int ObjectiveLeafCount,
    [property: JsonPropertyName("mapResolvedLeafCount")] int MapResolvedLeafCount,
    [property: JsonPropertyName("mapUnresolvedLeafCount")] int MapUnresolvedLeafCount,
    [property: JsonPropertyName("objectives")] IReadOnlyList<QuestIndexObjectiveDto> Objectives
);

/// <summary>
/// Response returned by <c>/questboard/api/debug/quest-tree</c>.
/// </summary>
public sealed record QuestTreeDebugDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("questName")] string QuestName,
    [property: JsonPropertyName("rootsCount")] int RootsCount,
    [property: JsonPropertyName("nodeCount")] int NodeCount,
    [property: JsonPropertyName("leafCount")] int LeafCount,
    [property: JsonPropertyName("leaves")] IReadOnlyList<QuestTreeDebugNodeDto> Leaves,
    [property: JsonPropertyName("roots")] object? Roots
);

/// <summary>
/// Debug representation of a condition node produced while traversing quest condition trees.
/// </summary>
public sealed record QuestTreeDebugNodeDto
{
    /// <summary>Dot-delimited path from the root (used for diagnostics only).</summary>
    [JsonPropertyName("path")]
    public string Path { get; init; }

    /// <summary>Depth in the debug tree.</summary>
    [JsonPropertyName("depth")]
    public int Depth { get; init; }

    /// <summary>Condition type string as found in the raw JSON.</summary>
    [JsonPropertyName("conditionType")]
    public string ConditionType { get; init; }

    /// <summary>Raw <c>id</c> field value, when present.</summary>
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    /// <summary>Raw <c>_id</c> field value, when present.</summary>
    [JsonPropertyName("_id")]
    public string? MongoId { get; init; }

    /// <summary>Resolved condition GUID used for objective identity.</summary>
    [JsonPropertyName("resolvedId")]
    public string ResolvedId { get; init; }

    /// <summary>Where <see cref="ResolvedId"/> originated (diagnostics only).</summary>
    [JsonPropertyName("idSource")]
    public string IdSource { get; init; }

    /// <summary>Keys present on this JSON node.</summary>
    [JsonPropertyName("keys")]
    public IReadOnlyList<string> Keys { get; init; }

    /// <summary>Identifier sources found among child nodes.</summary>
    [JsonPropertyName("childSourcesFound")]
    public IReadOnlyList<string> ChildSourcesFound { get; init; }

    /// <summary>Total number of child nodes.</summary>
    [JsonPropertyName("childCount")]
    public int ChildCount { get; init; }

    /// <summary>True when this node is a leaf (represents an objective row).</summary>
    [JsonPropertyName("isLeaf")]
    public bool IsLeaf { get; init; }

    /// <summary>Creates a debug node DTO.</summary>
    [JsonConstructor]
    public QuestTreeDebugNodeDto(
        string path,
        int depth,
        string conditionType,
        string? id,
        string? mongoId,
        string resolvedId,
        string idSource,
        IReadOnlyList<string> keys,
        IReadOnlyList<string> childSourcesFound,
        int childCount,
        bool isLeaf)
    {
        Path = path;
        Depth = depth;
        ConditionType = conditionType;
        Id = id;
        MongoId = mongoId;
        ResolvedId = resolvedId;
        IdSource = idSource;
        Keys = keys;
        ChildSourcesFound = childSourcesFound;
        ChildCount = childCount;
        IsLeaf = isLeaf;
    }
}
