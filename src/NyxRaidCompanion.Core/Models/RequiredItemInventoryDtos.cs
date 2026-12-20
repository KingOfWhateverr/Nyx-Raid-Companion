using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record RequiredItemInventoryStackDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("count")] long Count,
    [property: JsonPropertyName("foundInRaid")] bool FoundInRaid,
    [property: JsonPropertyName("dogtagLevel")] int? DogtagLevel = null,
    [property: JsonPropertyName("durabilityPercent")] double? DurabilityPercent = null,
    [property: JsonPropertyName("isEncoded")] bool? IsEncoded = null,
    [property: JsonPropertyName("equippedCount"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long EquippedCount = 0,
    [property: JsonPropertyName("dogtagSide"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DogtagSide = null,
    [property: JsonPropertyName("carriedCount"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long CarriedCount = 0);

public sealed record RequiredItemInventoryVersionResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount);

public sealed record RequiredItemInventoryUnchangedResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("unchanged")] bool Unchanged,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount);

public sealed record RequiredItemCategoryCountDto(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("fir")] int Fir);

public sealed record LoadoutItemRefDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("slotId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SlotId = null);

public sealed record EquippedWeaponSnapshotDto(
    [property: JsonPropertyName("slotId")] string SlotId,
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("attachedMods")] IReadOnlyList<LoadoutItemRefDto> AttachedMods);

public sealed record CarriedLoadoutItemDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("firCount")] int FirCount,
    [property: JsonPropertyName("inSecuredContainerCount")] int InSecuredContainerCount,
    [property: JsonPropertyName("inSpecialSlotCount"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int InSpecialSlotCount = 0);

public sealed record TaskInventoryItemDto(
    [property: JsonPropertyName("itemId")] string ItemId,
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("label")] string Label);

public sealed record PmcLoadoutSnapshotDto(
    [property: JsonPropertyName("equippedWeapons")] IReadOnlyList<EquippedWeaponSnapshotDto> EquippedWeapons,
    [property: JsonPropertyName("equippedGear")] IReadOnlyList<LoadoutItemRefDto> EquippedGear,
    [property: JsonPropertyName("carriedItems")] IReadOnlyList<CarriedLoadoutItemDto> CarriedItems,
    [property: JsonPropertyName("taskRaidItems")] IReadOnlyList<TaskInventoryItemDto> TaskRaidItems,
    [property: JsonPropertyName("taskStashItems")] IReadOnlyList<TaskInventoryItemDto> TaskStashItems);

public sealed record CashBalancesDto(
    [property: JsonPropertyName("rub")] long Rub,
    [property: JsonPropertyName("usd")] long Usd,
    [property: JsonPropertyName("eur")] long Eur);

public sealed record RequiredItemInventoryResponseDto(
    [property: JsonPropertyName("apiVersion")] string ApiVersion,
    [property: JsonPropertyName("indexVersion")] string IndexVersion,
    [property: JsonPropertyName("itemsVersion")] string ItemsVersion,
    [property: JsonPropertyName("generatedAtUtc")] string GeneratedAtUtc,
    [property: JsonPropertyName("profile")] TaskStatusProfileDto Profile,
    [property: JsonPropertyName("trackedTemplateCount")] int TrackedTemplateCount,
    [property: JsonPropertyName("items")] IReadOnlyList<RequiredItemInventoryStackDto> Items,
    [property: JsonPropertyName("categoryCounts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, RequiredItemCategoryCountDto>? CategoryCounts = null,
    [property: JsonPropertyName("loadout"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PmcLoadoutSnapshotDto? Loadout = null,
    [property: JsonPropertyName("ownedKeys"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OwnedKeyStatusDto>? OwnedKeys = null,
    [property: JsonPropertyName("cashBalances"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CashBalancesDto? CashBalances = null,
    [property: JsonPropertyName("scavItems")] IReadOnlyList<ScavInventoryItemDto>? ScavItems = null,
    [property: JsonPropertyName("categoryMatchedItemNames")] IReadOnlyDictionary<string, IReadOnlyList<string>>? CategoryMatchedItemNames = null,
    [property: JsonPropertyName("stashWeaponDurabilities")] IReadOnlyList<StashWeaponDurabilityDto>? StashWeaponDurabilities = null);

public sealed record ScavInventoryItemDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("label")] string? Label = null);

public sealed record StashWeaponDurabilityDto(
    [property: JsonPropertyName("templateId")] string TemplateId,
    [property: JsonPropertyName("durability")] double Durability,
    [property: JsonPropertyName("maxDurability")] double MaxDurability);
