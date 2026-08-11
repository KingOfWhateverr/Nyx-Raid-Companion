using System.Collections.Generic;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

internal sealed record ItemReqGroup(
    string Key,
    bool FoundInRaid,
    string TargetMatch,
    IReadOnlyList<string> TargetItemTpls,
    IReadOnlyList<string>? TargetItemLabels,
    int? DogtagLevel,
    double? MinDurability,
    double? MaxDurability,
    bool? IsEncoded,
    int TotalQuantity,
    IReadOnlyList<ItemReqEntry> Entries
);
