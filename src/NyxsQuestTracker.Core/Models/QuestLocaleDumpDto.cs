using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

public sealed record QuestLocaleDumpDto(
    string QuestId,
    string Language,
    DateTime GeneratedAtUtc,
    IReadOnlyList<QuestLocaleEntryDto> Entries);

public sealed record QuestLocaleEntryDto(
    string Scope,
    string Key,
    string? ConditionId,
    string Value,
    bool Resolved);
