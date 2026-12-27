using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record MapExfilDto(
    [property: JsonPropertyName("exitName")] string ExitName,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("passageRequirement")] string? PassageRequirement = null,
    [property: JsonPropertyName("requiredItemTpl")] string? RequiredItemTpl = null,
    [property: JsonPropertyName("requiredItemLabel")] string? RequiredItemLabel = null,
    [property: JsonPropertyName("requiredItemCount")] int? RequiredItemCount = null,
    [property: JsonPropertyName("requiredSlot")] string? RequiredSlot = null,
    [property: JsonPropertyName("requirementTip")] string? RequirementTip = null,
    [property: JsonPropertyName("eligibleForPmc")] bool? EligibleForPmc = null,
    [property: JsonPropertyName("requirements"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MapExfilRequirementDto>? Requirements = null,
    [property: JsonPropertyName("isTransit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsTransit = false,
    [property: JsonPropertyName("targetMapId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetMapId = null,
    [property: JsonPropertyName("targetMapName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetMapName = null,
    [property: JsonPropertyName("eligibleForScav"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? EligibleForScav = null);

public sealed record MapExfilRequirementDto(
    [property: JsonPropertyName("passageRequirement")] string? PassageRequirement,
    [property: JsonPropertyName("requiredItemTpl")] string? RequiredItemTpl,
    [property: JsonPropertyName("requiredItemLabel")] string? RequiredItemLabel,
    [property: JsonPropertyName("requiredItemCount")] int? RequiredItemCount,
    [property: JsonPropertyName("requiredSlot")] string? RequiredSlot,
    [property: JsonPropertyName("requirementTip")] string? RequirementTip);
