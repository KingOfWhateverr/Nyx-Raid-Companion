using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Normalized fail-rule metadata extracted from raw quest fail roots.
/// This preserves consequence semantics that are otherwise lost when fail conditions
/// are flattened into plain objective text.
/// </summary>
public sealed record QuestFailRuleDto(
    [property: JsonPropertyName("rootConditionId")] string RootConditionId,
    [property: JsonPropertyName("rootConditionType")] string? RootConditionType,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("triggerKind")] string TriggerKind,
    [property: JsonPropertyName("effectKind")] string EffectKind,
    [property: JsonPropertyName("effectScope")] string EffectScope,
    [property: JsonPropertyName("targetQuestId")] string? TargetQuestId = null,
    [property: JsonPropertyName("targetStatuses")] IReadOnlyList<int>? TargetStatuses = null,
    [property: JsonPropertyName("triggerConditionTypes")] IReadOnlyList<string>? TriggerConditionTypes = null,
    [property: JsonPropertyName("targetIds")] IReadOnlyList<string>? TargetIds = null,
    [property: JsonPropertyName("killTargets")] IReadOnlyList<string>? KillTargets = null,
    [property: JsonPropertyName("killBotRoles")] IReadOnlyList<string>? KillBotRoles = null,
    [property: JsonPropertyName("exitStatuses")] IReadOnlyList<string>? ExitStatuses = null,
    [property: JsonPropertyName("locationIds")] IReadOnlyList<string>? LocationIds = null,
    [property: JsonPropertyName("zoneIds")] IReadOnlyList<string>? ZoneIds = null,
    [property: JsonPropertyName("traderId")] string? TraderId = null,
    [property: JsonPropertyName("compareMethod")] string? CompareMethod = null,
    [property: JsonPropertyName("value")] double? Value = null,
    [property: JsonPropertyName("oneSessionOnly")] bool? OneSessionOnly = null,
    [property: JsonPropertyName("isResetOnConditionFailed")] bool? IsResetOnConditionFailed = null,
    [property: JsonPropertyName("doNotResetIfCounterCompleted")] bool? DoNotResetIfCounterCompleted = null
);
