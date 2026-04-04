using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Best-effort zone-to-map catalog derived from quest templates and locale strings.
/// </summary>
/// <remarks>
/// This snapshot is fallback data only. It helps reduce unresolved grouping when locale text names
/// a map explicitly, but the authoritative source is still the client-supplied zone catalog because
/// quest trigger zones are runtime client scene objects.
/// </remarks>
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

/// <summary>
/// One piece of evidence used to derive a zone-to-map mapping.
/// </summary>
public sealed record DerivedZoneEvidenceDto(
    [property: JsonPropertyName("questId")] string QuestId,
    [property: JsonPropertyName("conditionType")] string ConditionType,
    [property: JsonPropertyName("matchedMapId")] string MatchedMapId,
    [property: JsonPropertyName("matchedMapName")] string MatchedMapName,
    [property: JsonPropertyName("objectiveText")] string ObjectiveText
);
