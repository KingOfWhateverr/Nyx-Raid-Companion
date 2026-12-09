using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record TraderLoyaltyThresholdDto(
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("minLevel")] int MinLevel,
    [property: JsonPropertyName("minSalesSum")] double MinSalesSum,
    [property: JsonPropertyName("minStanding")] double MinStanding);
