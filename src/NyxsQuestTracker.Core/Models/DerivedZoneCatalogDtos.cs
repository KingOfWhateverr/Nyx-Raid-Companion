using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// A best-effort zone-to-map catalog derived from quest templates and locale strings.
/// <para>
/// This catalog is NOT authoritative. It exists to provide a deterministic, inspectable fallback
/// that can reduce "(unresolved)" grouping noise when objective locale strings explicitly name
/// a map (e.g., "... on Woods").
/// </para>
/// <para>
/// The authoritative catalog remains the client-supplied zone catalog, because quest trigger
/// zones are runtime client scene objects (e.g., <c>TriggerWithId</c> instances).
/// </para>
/// </summary>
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
