using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

internal sealed record GraphObjective(
    string MapName,
    string? QuestType,
    string? ConditionText,
    string CompletionState
);
