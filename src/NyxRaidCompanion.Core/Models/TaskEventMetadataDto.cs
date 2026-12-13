using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record TaskEventMetadataDto(
    [property: JsonPropertyName("isOfferGate")] bool IsOfferGate,
    [property: JsonPropertyName("gateTaskIds")] IReadOnlyList<string> GateTaskIds,
    [property: JsonPropertyName("categories")] IReadOnlyList<string> Categories);
