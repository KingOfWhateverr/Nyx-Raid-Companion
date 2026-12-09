using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record RequiredItemInventoryStackDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("dogtagLevel")] int? DogtagLevel = null,
    [property: JsonPropertyName("durabilityPercent")] double? DurabilityPercent = null,
    [property: JsonPropertyName("isEncoded")] bool? IsEncoded = null);

public sealed record RequiredItemInventoryVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount);

public sealed record RequiredItemInventoryUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount);

public sealed record RequiredItemCategoryCountDto(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("fir")] int Fir);

public sealed record RequiredItemInventoryResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] QuestStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount,
    [property: JsonPropertyName("items")] IReadOnlyList<RequiredItemInventoryStackDto> Items,
    [property: JsonPropertyName("categoryCounts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? CategoryCounts = null);
