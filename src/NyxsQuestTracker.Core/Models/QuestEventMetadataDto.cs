using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record QuestEventMetadataDto(
    [property: JsonPropertyName("isOfferGate")] bool IsOfferGate,
    [property: JsonPropertyName("gateQuestIds")] IReadOnlyList<string> GateQuestIds,
    [property: JsonPropertyName("categories")] IReadOnlyList<string> Categories);
