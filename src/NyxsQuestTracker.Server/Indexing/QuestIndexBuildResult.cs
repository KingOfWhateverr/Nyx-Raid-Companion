using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed record QuestIndexBuildResult(
    QuestIndexResponseDto Dto,
    Dictionary<string, int> UnknownConditionTypes,
    bool Success,
    string ContentHash,
    ConditionDiagnosticsResponseDto ConditionDiagnostics,
    MinLevelDiagnosticsResponseDto MinLevelDiagnostics);
