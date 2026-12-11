using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record TraderOfferCostItemDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("isCurrency")] bool IsCurrency,
    [property: JsonPropertyName("dogtagMinLevel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DogtagMinLevel = null,
    [property: JsonPropertyName("dogtagSide"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DogtagSide = null);

public sealed record TraderItemOfferDto(
    [property: JsonPropertyName("assortId")] string AssortId,
    [property: JsonPropertyName("itemTpl")] string ItemTpl,
    [property: JsonPropertyName("traderId")] string TraderId,
    [property: JsonPropertyName("traderName")] string TraderName,
    [property: JsonPropertyName("loyaltyLevel")] int LoyaltyLevel,
    [property: JsonPropertyName("isBarter")] bool IsBarter,
    [property: JsonPropertyName("costs")] IReadOnlyList<TraderOfferCostItemDto> Costs,
    [property: JsonPropertyName("requiredQuestId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequiredQuestId = null,
    [property: JsonPropertyName("requiredQuestStage"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequiredQuestStage = null,
    [property: JsonPropertyName("buyRestrictionMax"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BuyRestrictionMax = null);
