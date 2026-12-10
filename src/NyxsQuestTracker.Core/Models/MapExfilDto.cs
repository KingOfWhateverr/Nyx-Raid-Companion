using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

public sealed record MapExfilDto(
    [property: JsonPropertyName("exitName")] string ExitName,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("passageRequirement")] string? PassageRequirement = null,
    [property: JsonPropertyName("requiredItemTpl")] string? RequiredItemTpl = null,
    [property: JsonPropertyName("requiredItemLabel")] string? RequiredItemLabel = null,
    [property: JsonPropertyName("requiredItemCount")] int? RequiredItemCount = null,
    [property: JsonPropertyName("requiredSlot")] string? RequiredSlot = null,
    [property: JsonPropertyName("requirementTip")] string? RequirementTip = null,
    [property: JsonPropertyName("eligibleForPmc")] bool? EligibleForPmc = null);
