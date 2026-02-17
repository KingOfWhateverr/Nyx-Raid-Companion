using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

internal sealed record GraphQuest(
    string QuestId,
    string Title,
    string TraderId,
    string TraderName,
    int? MinLevel,
    IReadOnlyList<string> PrereqIds,
    int? AcceptDelaySecondsMin,
    int? AcceptDelaySecondsMax,
    IReadOnlyList<QuestRewardDto> Rewards,
    IReadOnlyList<GraphObjective> Objectives,
    IReadOnlyList<GraphObjective> FailObjectives
);
