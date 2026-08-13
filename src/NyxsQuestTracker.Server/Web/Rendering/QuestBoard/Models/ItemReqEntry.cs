using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

internal sealed record ItemReqEntry(
    string Source,
    string QuestId,
    string TraderId,
    string TraderName,
    string QuestTitle,
    string ObjectiveId,
    string ObjectiveType,
    string ConditionText,
    bool FoundInRaid,
    int Quantity,
    string TargetMatch,
    IReadOnlyList<string> TargetItemTpls,
    IReadOnlyList<string>? TargetItemLabels,
    int? DogtagLevel,
    double? MinDurability,
    double? MaxDurability,
    bool? IsEncoded,
    bool IsSoon = false
);
