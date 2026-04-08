using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

// Fallback data only. This can reduce unresolved grouping when locale text names a map
// explicitly, but the client-supplied zone catalog remains authoritative because quest
// trigger zones are runtime client scene objects.
public sealed record DerivedZoneCatalogSnapshotDto(
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("zoneCandidateCount")] int ZoneCandidateCount,
    [property: JsonPropertyName("mappedZoneCount")] int MappedZoneCount,
    [property: JsonPropertyName("ambiguousZoneCount")] int AmbiguousZoneCount,
    [property: JsonPropertyName("unknownZoneCount")] int UnknownZoneCount,
    [property: JsonPropertyName("zoneToMap")] IReadOnlyDictionary<string, string> ZoneToMap,
    [property: JsonPropertyName("ambiguousZones")] IReadOnlyDictionary<string, IReadOnlyList<string>> AmbiguousZones,
    [property: JsonPropertyName("sampleEvidence")] IReadOnlyDictionary<string, IReadOnlyList<DerivedZoneEvidenceDto>> SampleEvidence
);

public sealed record DerivedZoneEvidenceDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("matchedMapId")] string MatchedMapId,
    [property: JsonPropertyName("matchedMapName")] string MatchedMapName,
    [property: JsonPropertyName("objectiveText")] string ObjectiveText
);
