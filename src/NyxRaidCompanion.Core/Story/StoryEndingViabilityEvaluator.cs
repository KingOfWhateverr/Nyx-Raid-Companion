using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Core.Story;

public sealed record StoryProfileSnapshot(
    IReadOnlyDictionary<string, int> StepStatuses,
    IReadOnlyDictionary<string, int> SideTaskStatuses,
    IReadOnlyDictionary<string, int> Variables,
    IReadOnlyDictionary<string, string> CompletableItems,
    IReadOnlySet<string> AchievedEndingIds,
    IReadOnlySet<string> InventoryItemTpls,
    int IntelCenterLevel, double FenceStanding, double BtrStanding);

public sealed record StoryEvaluation(string ArmoredCaseChoice, IReadOnlyList<StoryEndingLiveStatusDto> EndingStates,
    IReadOnlyDictionary<string, string> EvidenceStates, IReadOnlyDictionary<string, string> TapeStates,
    IReadOnlyList<StoryActiveHazardDto> ActiveHazards, int MajorEvidenceDelivered, int MajorEvidenceLost, int MinorEvidenceDelivered);

public static class StoryEndingViabilityEvaluator
{
    public const string Savior = "68a6e8f1a7455e5e23099ad8";
    public const string Survivor = "68a6e8c834a37e244710d516";
    public const string Debtor = "68a6028ef4c23ebbbc49da4b";
    public const string Fallen = "68a6e8e4a8d0bee0b5324d96";
    public const string SkierTask = "67460662d0fbbc74ca0f7229";

    private static readonly string[] TrustTasks = ["6391d90f4ed9512be67647df", "6391d912f8e5dd32bf4e3ab2"];

    // These loose items are linked to nearby visits, not awarded by those steps.
    public static bool HasExclusiveSource(StoryEvidenceItemDto item) => item.SourceStepId != null &&
        item.ItemTpl is not ("689b5072665c386d9c007a41" or "6888958794cca0a80b070ae9" or "69bb4673d6c67f6265004aca");

    public static StoryEvaluation Evaluate(StoryIndexResponseDto index, StoryProfileSnapshot profile)
    {
        int Status(string? id) => id is null ? 0 : profile.StepStatuses.GetValueOrDefault(id);
        int Variable(string id) => profile.Variables.GetValueOrDefault(id);
        string Item(string id) => profile.CompletableItems.GetValueOrDefault(id) ??
            (profile.InventoryItemTpls.Contains(id) ? "InInventory" : "Missing");
        var choice = Status("679cdee4ce3a208fee0ad657") == 4 ? "GaveToPrapor" :
            Variable("68d82af444abe9f4e6f8fbaf") >= 1 || Status("68cd7d6d9510d63fdb05a76a") == 4 ? "KeptForSelf" : "Undecided";
        var catalog = index.EvidenceCatalog;
        var ids = StringComparer.OrdinalIgnoreCase;
        var seen = new HashSet<string>(ids);
        var major = catalog.MajorItems.Where(x => seen.Add(x.VariableId)).ToArray();
        var minor = catalog.MinorItems.Where(x => seen.Add(x.VariableId)).ToArray();
        var items = major.Concat(minor).ToArray();
        var evidence = items.ToDictionary(x => x.VariableId, x => Variable(x.VariableId) >= 1 ? "Delivered" :
            Item(x.ItemTpl) == "Completed" ? "ReadyToDeliver" : HasExclusiveSource(x) && Status(x.SourceStepId) == 5 ? "Lost" :
            Item(x.ItemTpl) == "InInventory" ? "NeedsInteract" : "Missing", ids);
        var tapes = index.Tapes.DistinctBy(t => t.TapeId, ids).ToDictionary(t => t.TapeId, t => items.Any(x => ids.Equals(x.ItemTpl, t.TapeId) && Variable(x.VariableId) >= 1)
            ? "Delivered" : Item(t.TapeId) == "Completed" ? "Listened" : Item(t.TapeId), ids);
        int Delivered(StoryEvidenceItemDto x) => evidence[x.VariableId] == "Delivered" ? 1 : 0;
        var lost = major.Count(x => evidence[x.VariableId] == "Lost");
        var margin = major.Length - lost - catalog.MajorRequiredCount;
        var fork = Variable("68dc255a8d8c1b4d15d35d83");
        var route = fork == 3 ? Survivor : Variable("690e6ae5b52cfb6764b616eb") >= 1 ? Fallen :
            Variable("68e7e8eb34adb6ab4b111312") == 4 || Variable("69202c395daf7b6fe481c559") >= 1 ? Debtor : null;
        var conflict = profile.SideTaskStatuses.GetValueOrDefault(SkierTask) == 4 ||
            Status("68e9156369a053d132045c56") == 5 || Status("67bdf2cecf0cc29475092199") == 5;
        StoryEndingLiveStatusDto EvaluateEnding(StoryEndingDto ending)
        {
            var id = ending.EndingId;
            var reasons = new List<string>();
            var achieved = profile.AchievedEndingIds.Contains(id) || profile.AchievedEndingIds.Contains(ending.SystemName) || Status(ending.FinaleStepId) == 4;
            var locked = route != null && route != id;
            if (locked) reasons.Add("Your decision with Mr. Kerman committed you to another ending.");
            if (id == Savior)
            {
                locked |= margin < 0 || conflict;
                if (conflict) reasons.Add("The BTR Driver and Fence route is closed. Check Choose Your Friends Wisely and both reputation steps.");
                if (margin < 0) reasons.Add("Too few major pieces of evidence remain.");
                if (margin == 0) reasons.Add("No spare major evidence remains. Deliver every remaining piece.");
            }
            var state = achieved ? "Achieved" : locked ? "LockedOut" : id == Savior && margin == 0 ? "AtRisk" :
                route == id || Status(ending.FinaleStepId) is 2 or 3 || (id == Savior && fork == 2) ? "ActiveRoute" : "Achievable";
            long? cost = id != Survivor || choice == "Undecided" ? null : choice == "GaveToPrapor" ? 300_000_000 : 500_000_000;
            return new(id, ending.SystemName, state, achieved ? [] : reasons, cost, id == Savior ? margin : null);
        }
        var endings = index.Endings.Select(EvaluateEnding).ToArray();
        return new(choice, endings, evidence, tapes, Hazards(index, profile, endings, choice), major.Sum(Delivered), lost, minor.Sum(Delivered));
    }

    private static List<StoryActiveHazardDto> Hazards(StoryIndexResponseDto index, StoryProfileSnapshot profile,
        StoryEndingLiveStatusDto[] endings, string choice)
    {
        int Status(string id) => profile.StepStatuses.GetValueOrDefault(id);
        bool Active(string id) => Status(id) is 2 or 3;
        var skierStatus = profile.SideTaskStatuses.GetValueOrDefault(SkierTask);
        var results = new List<StoryActiveHazardDto>();
        foreach (var a in index.Advisories)
        {
            var chapter = index.Chapters.FirstOrDefault(x => StringComparer.OrdinalIgnoreCase.Equals(x.ChapterId, a.ChapterId));
            var open = chapter != null && Status(chapter.ChapterId) is not (4 or 5) &&
                (Active(chapter.ChapterId) || chapter.Steps.Any(x => Active(x.StepId)));
            var step = a.StepIds.FirstOrDefault(Active);
            var side = a.AdvisoryId switch
            {
                "skier" => SkierTask,
                "hangover" => "69c2a2d004de49c8f0055a3d",
                "trust" or "batya-trust" => TrustTasks
                    .FirstOrDefault(id => profile.SideTaskStatuses.GetValueOrDefault(id) is 2 or 3),
                _ => null
            };
            var show = a.AdvisoryId switch
            {
                "arrs" => open && Status("6914d59b1bd36f988e0d95bc") != 4 && Status("68588ee109509e9fa1045b38") is not (4 or 5),
                "batya" => open && Status("68caba4119f13a8d1b0ad3ac") != 4 && a.StepIds.Take(2).Any(x => Status(x) is not (4 or 5)),
                "skier" => skierStatus is not (4 or 5) && (skierStatus is 1 or 2 or 3 || Active("68da33fe00868edcb6025ac4")) &&
                    Status("68e9156369a053d132045c56") != 4 && endings.Any(x => x.EndingId == Savior && x.State is not ("LockedOut" or "Achieved")),
                "labyrinth" => open && Status("68e3a3e51edf1ca810009a99") != 4,
                "read" => profile.CompletableItems.Values.Contains("InInventory"),
                "case" => step != null && choice == "Undecided",
                "rfid" => a.StepIds.Count > 0 && Active(a.StepIds[0]),
                "hangover" => step != null && profile.SideTaskStatuses.GetValueOrDefault(side!) is not (4 or 5),
                "trust" or "batya-trust" => open && side != null,
                "blue" => step != null && !a.StepIds.Any(x => Status(x) == 4),
                "reserve" => a.StepIds.Count > 0 && step != null && Status(a.StepIds[0]) != 4 && a.StepIds.Skip(1).Any(x => Status(x) is not (4 or 5)),
                "streak" or "interchange" or "shoreline" or "loot" => step != null && Status(step) == 2,
                _ => step != null
            };
            if (show) results.Add(new(a.AdvisoryId, a.Severity, a.Category, a.ChapterId, chapter?.Name ?? "General", step, a.MapId, side, a.Title, a.Message));
        }
        return results;
    }
}
