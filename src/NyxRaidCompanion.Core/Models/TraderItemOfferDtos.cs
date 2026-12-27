using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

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
    [property: JsonPropertyName("requiredTaskId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequiredTaskId = null,
    [property: JsonPropertyName("requiredTaskTitle"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequiredTaskTitle = null,
    [property: JsonPropertyName("requiredTaskIsEvent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RequiredTaskIsEvent = false,
    [property: JsonPropertyName("requiredTaskStage"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RequiredTaskStage = null,
    [property: JsonPropertyName("buyRestrictionMax"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? BuyRestrictionMax = null,
    [property: JsonPropertyName("roubleEquivalent"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RoubleEquivalent = null,
    [property: JsonPropertyName("bundleItemTpl"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BundleItemTpl = null,
    [property: JsonPropertyName("bundleItemLabel"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BundleItemLabel = null,
    [property: JsonPropertyName("isRotatingStock")] bool IsRotatingStock = false,
    [property: JsonPropertyName("isOutOfStock"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsOutOfStock = false,
    [property: JsonPropertyName("availableStock"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AvailableStock = null);
