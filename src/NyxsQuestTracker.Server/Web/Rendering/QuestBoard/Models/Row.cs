using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

/// <summary>
/// A single rendered objective row with stable ordering and structural metadata.
/// </summary>
internal sealed record Row(
    QuestTreeTraderDto Trader,
    QuestBranchDto Quest,
    QuestConditionNodeDto Objective,
    int Order,
    int Depth,
    string ObjectiveNumber,
    bool IsOptional,
    bool IsGated,
    bool IsGating,
    int UnlocksCount,
    IReadOnlyList<string> GatedByConditionIds,
    IReadOnlyList<string> UnlocksConditionIds);
