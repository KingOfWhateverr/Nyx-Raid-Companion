using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Debug payload: locale strings associated with a quest and its objective conditions.
/// </summary>
public sealed record QuestLocaleDumpDto(
    string QuestId,
    string Language,
    DateTime GeneratedAtUtc,
    IReadOnlyList<QuestLocaleEntryDto> Entries);

/// <summary>
/// A single locale entry.
/// </summary>
public sealed record QuestLocaleEntryDto(
    string Scope,
    string Key,
    string? ConditionId,
    string Value,
    bool Resolved);
