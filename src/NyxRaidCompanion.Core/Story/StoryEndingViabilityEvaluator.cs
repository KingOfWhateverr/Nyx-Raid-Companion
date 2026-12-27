using NyxRaidCompanion.Core.Models;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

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

/// <summary>
/// Evaluates Savior, Survivor, Debtor and Fallen from recorded endings and Kerman decisions.
/// Savior's margin is obtainable major evidence minus the required count. The Armored Case
/// choice sets Survivor's buyout. Active steps and side-task conflicts select live advisories.
/// </summary>
public static class StoryEndingViabilityEvaluator
{
    private const int PursueSavior = 2;
    private const int CommitToSurvivor = 3;
    private const int CommitToDebtor = 4;
    private const long PraporBuyout = 300_000_000;
    private const long KeptCaseBuyout = 500_000_000;

    public const string Savior = StorylineIds.Savior;
    public const string Survivor = StorylineIds.Survivor;
    public const string Debtor = StorylineIds.Debtor;
    public const string Fallen = StorylineIds.Fallen;
    public const string SkierTask = StorylineIds.SkierTask;

    private static readonly string[] TrustTasks = [StorylineIds.MakeAmends, StorylineIds.MakeAmendsAlternate];

    // These loose items are linked to nearby visits, not awarded by those steps.
    public static bool HasExclusiveSource(StoryEvidenceItemDto item) => item.SourceStepId != null &&
        item.ItemTpl is not (StorylineIds.LabFolderTpl or StorylineIds.GnezdoTapeTpl or StorylineIds.BoreasTapeTpl);

    public static StoryEvaluation Evaluate(StoryIndexResponseDto index, StoryProfileSnapshot profile)
    {
        TaskStatus Status(string? id) => id is null ? TaskStatus.Locked : (TaskStatus)profile.StepStatuses.GetValueOrDefault(id);
        int Variable(string id) => profile.Variables.GetValueOrDefault(id);
        string Item(string id) => profile.CompletableItems.GetValueOrDefault(id) ??
            (profile.InventoryItemTpls.Contains(id) ? "InInventory" : "Missing");
        var choice = "Undecided";
        if (Status(StorylineIds.GiveCaseToPrapor) == TaskStatus.Success)
        {
            choice = "GaveToPrapor";
        }
        else if (Variable(StorylineIds.KeptCaseVariable) >= 1 || Status(StorylineIds.KeepCase) == TaskStatus.Success)
        {
            choice = "KeptForSelf";
        }

        var catalog = index.EvidenceCatalog;
        var ids = StringComparer.OrdinalIgnoreCase;
        var seen = new HashSet<string>(ids);
        var major = catalog.MajorItems.Where(piece => seen.Add(piece.VariableId)).ToArray();
        var minor = catalog.MinorItems.Where(piece => seen.Add(piece.VariableId)).ToArray();
        var items = major.Concat(minor).ToArray();
        string EvidenceState(StoryEvidenceItemDto piece)
        {
            if (Variable(piece.VariableId) >= 1) return "Delivered";
            var state = Item(piece.ItemTpl);
            if (state == "Completed") return "ReadyToDeliver";
            if (HasExclusiveSource(piece) && Status(piece.SourceStepId) == TaskStatus.Fail) return "Lost";
            return state == "InInventory" ? "NeedsInteract" : "Missing";
        }

        var evidence = items.ToDictionary(piece => piece.VariableId, EvidenceState, ids);
        bool Delivered(StoryEvidenceItemDto piece) => evidence[piece.VariableId] == "Delivered";
        var deliveredTemplates = items.Where(Delivered).Select(piece => piece.ItemTpl).ToHashSet(ids);
        string TapeState(StoryTapeDto tape)
        {
            if (deliveredTemplates.Contains(tape.TapeId)) return "Delivered";
            var state = Item(tape.TapeId);
            return state == "Completed" ? "Listened" : state;
        }

        var tapes = index.Tapes.DistinctBy(tape => tape.TapeId, ids).ToDictionary(tape => tape.TapeId, TapeState, ids);
        var lost = major.Count(piece => evidence[piece.VariableId] == "Lost");
        var margin = major.Length - lost - catalog.MajorRequiredCount;
        var fork = Variable(StorylineIds.KermanChoice);
        string? route = null;
        if (fork == CommitToSurvivor) route = Survivor;
        else if (Variable(StorylineIds.FallenVariable) >= 1) route = Fallen;
        else if (Variable(StorylineIds.DebtorChoice) == CommitToDebtor || Variable(StorylineIds.DebtorVariable) >= 1) route = Debtor;

        var conflict = (TaskStatus)profile.SideTaskStatuses.GetValueOrDefault(SkierTask) == TaskStatus.Success ||
            Status(StorylineIds.DriverReputation) == TaskStatus.Fail || Status(StorylineIds.FenceReputation) == TaskStatus.Fail;
        StoryEndingLiveStatusDto EvaluateEnding(StoryEndingDto ending)
        {
            var id = ending.EndingId;
            var reasons = new List<string>();
            var achieved = profile.AchievedEndingIds.Contains(id) || profile.AchievedEndingIds.Contains(ending.SystemName) || Status(ending.FinaleStepId) == TaskStatus.Success;
            var locked = route != null && route != id;
            if (locked) reasons.Add("Your decision with Mr. Kerman committed you to another ending.");
            if (id == Savior)
            {
                locked |= margin < 0 || conflict;
                if (conflict) reasons.Add("The BTR Driver and Fence route is closed. Check Choose Your Friends Wisely and both reputation steps.");
                if (margin < 0) reasons.Add("Too few major pieces of evidence remain.");
                if (margin == 0) reasons.Add("No spare major evidence remains. Deliver every remaining piece.");
            }
            var state = "Achievable";
            if (achieved) state = "Achieved";
            else if (locked) state = "LockedOut";
            else if (id == Savior && margin == 0) state = "AtRisk";
            else if (route == id || IsActive(Status(ending.FinaleStepId)) || (id == Savior && fork == PursueSavior))
            {
                state = "ActiveRoute";
            }

            long? cost = (id, choice) switch
            {
                (Survivor, "GaveToPrapor") => PraporBuyout,
                (Survivor, "KeptForSelf") => KeptCaseBuyout,
                _ => null
            };
            return new StoryEndingLiveStatusDto(
                EndingId: id,
                SystemName: ending.SystemName,
                State: state,
                Reasons: achieved ? [] : reasons,
                EstimatedRoubleCost: cost,
                MajorEvidenceMargin: id == Savior ? margin : null);
        }

        var endings = index.Endings.Select(EvaluateEnding).ToArray();
        return new StoryEvaluation(
            ArmoredCaseChoice: choice, EndingStates: endings, EvidenceStates: evidence, TapeStates: tapes,
            ActiveHazards: Hazards(index, profile, endings, choice), MajorEvidenceDelivered: major.Count(Delivered),
            MajorEvidenceLost: lost, MinorEvidenceDelivered: minor.Count(Delivered));
    }

    private static bool IsActive(TaskStatus status) => status is TaskStatus.Started or TaskStatus.AvailableForFinish;
    private static bool IsFinished(TaskStatus status) => status is TaskStatus.Success or TaskStatus.Fail;

    private static List<StoryActiveHazardDto> Hazards(StoryIndexResponseDto index, StoryProfileSnapshot profile,
        StoryEndingLiveStatusDto[] endings, string choice)
    {
        TaskStatus Status(string id) => (TaskStatus)profile.StepStatuses.GetValueOrDefault(id);
        TaskStatus SideStatus(string id) => (TaskStatus)profile.SideTaskStatuses.GetValueOrDefault(id);
        bool Active(string id) => IsActive(Status(id));
        var skierStatus = SideStatus(SkierTask);
        var results = new List<StoryActiveHazardDto>();
        foreach (var advisory in index.Advisories)
        {
            var chapter = index.Chapters.FirstOrDefault(candidate => StringComparer.OrdinalIgnoreCase.Equals(candidate.ChapterId, advisory.ChapterId));
            var open = chapter != null && !IsFinished(Status(chapter.ChapterId)) &&
                (Active(chapter.ChapterId) || chapter.Steps.Any(candidate => Active(candidate.StepId)));
            var step = advisory.StepIds.FirstOrDefault(Active);
            var side = advisory.AdvisoryId switch
            {
                "skier" => SkierTask,
                "hangover" => StorylineIds.Hangover,
                "trust" or "batya-trust" => TrustTasks
                    .FirstOrDefault(id => IsActive(SideStatus(id))),
                _ => null
            };
            if (advisory.AdvisoryId == "read")
            {
                var inInventoryKeys = profile.CompletableItems
                    .Where(static pair => string.Equals(pair.Value, "InInventory", StringComparison.OrdinalIgnoreCase))
                    .Select(static pair => pair.Key)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (inInventoryKeys.Count == 0) continue;

                var matchedChapters = new List<(string ChapterId, string ChapterName, string? StepId, List<string> ItemNames)>();
                foreach (var candidateChapter in index.Chapters)
                {
                    if (IsFinished(Status(candidateChapter.ChapterId))) continue;
                    var itemNames = new List<string>();
                    string? firstStepId = null;

                    foreach (var st in candidateChapter.Steps)
                    {
                        foreach (var obj in st.Objectives)
                        {
                            var matchedTpl = obj.RequiredItems?
                                .SelectMany(static ri => ri.TargetItemTpls)
                                .FirstOrDefault(tpl => !string.IsNullOrWhiteSpace(tpl) && inInventoryKeys.Contains(tpl));
                            var hit = ((obj.IsCompletableItem || obj.IsTape)
                                && ((!string.IsNullOrWhiteSpace(obj.TargetId) && inInventoryKeys.Contains(obj.TargetId))
                                    || (!string.IsNullOrWhiteSpace(obj.ConditionId) && inInventoryKeys.Contains(obj.ConditionId))))
                                || !string.IsNullOrWhiteSpace(matchedTpl);
                            if (!hit) continue;
                            firstStepId ??= st.StepId;
                            var label = !string.IsNullOrWhiteSpace(obj.TargetName) ? obj.TargetName! : obj.Text;
                            if (!string.IsNullOrWhiteSpace(label) && !itemNames.Contains(label, StringComparer.OrdinalIgnoreCase))
                            {
                                itemNames.Add(label);
                            }
                        }
                    }

                    foreach (var tape in index.Tapes)
                    {
                        if (!StringComparer.OrdinalIgnoreCase.Equals(tape.ChapterId, candidateChapter.ChapterId)) continue;
                        if (!inInventoryKeys.Contains(tape.TapeId)) continue;
                        firstStepId ??= tape.StepIds.Count > 0 ? tape.StepIds[0] : null;
                        if (!string.IsNullOrWhiteSpace(tape.Name) && !itemNames.Contains(tape.Name, StringComparer.OrdinalIgnoreCase))
                        {
                            itemNames.Add(tape.Name);
                        }
                    }

                    foreach (var ev in index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems))
                    {
                        if (!StringComparer.OrdinalIgnoreCase.Equals(ev.ChapterId, candidateChapter.ChapterId)) continue;
                        if (!inInventoryKeys.Contains(ev.ItemTpl) && !inInventoryKeys.Contains(ev.VariableId)) continue;
                        firstStepId ??= ev.SourceStepId;
                        if (!string.IsNullOrWhiteSpace(ev.Name) && !itemNames.Contains(ev.Name, StringComparer.OrdinalIgnoreCase))
                        {
                            itemNames.Add(ev.Name);
                        }
                    }

                    if (itemNames.Count > 0)
                    {
                        matchedChapters.Add((candidateChapter.ChapterId, candidateChapter.Name, firstStepId, itemNames));
                    }
                }

                if (matchedChapters.Count > 0)
                {
                    foreach (var match in matchedChapters)
                    {
                        var itemSummary = string.Join(", ", match.ItemNames.Take(3));
                        var message = match.ItemNames.Count > 3
                            ? $"{advisory.Message} ({itemSummary} +{match.ItemNames.Count - 3} more)"
                            : $"{advisory.Message} ({itemSummary})";
                        results.Add(new StoryActiveHazardDto(
                            HazardId: $"{advisory.AdvisoryId}:{match.ChapterId}",
                            Severity: advisory.Severity,
                            Category: advisory.Category,
                            ChapterId: match.ChapterId,
                            ChapterName: match.ChapterName,
                            StepId: match.StepId,
                            MapId: null,
                            RelatedSideTaskId: null,
                            Title: advisory.Title,
                            Message: message));
                    }
                }
                else if (!string.IsNullOrWhiteSpace(advisory.ChapterId)
                    && !string.Equals(advisory.ChapterId, "general", StringComparison.OrdinalIgnoreCase))
                {
                    var fallbackChapterName = index.Chapters
                        .FirstOrDefault(c => StringComparer.OrdinalIgnoreCase.Equals(c.ChapterId, advisory.ChapterId))?.Name
                        ?? "General";
                    results.Add(new StoryActiveHazardDto(
                        HazardId: advisory.AdvisoryId,
                        Severity: advisory.Severity,
                        Category: advisory.Category,
                        ChapterId: advisory.ChapterId,
                        ChapterName: fallbackChapterName,
                        StepId: null,
                        MapId: null,
                        RelatedSideTaskId: null,
                        Title: advisory.Title,
                        Message: advisory.Message));
                }

                continue;
            }

            var show = advisory.AdvisoryId switch
            {
                "arrs" => open && Status(StorylineIds.ArrsFlashDrive) != TaskStatus.Success && !IsFinished(Status(StorylineIds.ArrsSpecifications)),
                "batya" => open && Status(StorylineIds.BatyaReport) != TaskStatus.Success && advisory.StepIds.Take(2).Any(stepId => !IsFinished(Status(stepId))),
                "skier" => !IsFinished(skierStatus) && (skierStatus == TaskStatus.AvailableForStart || IsActive(skierStatus) || Active(StorylineIds.TicketChapter)) &&
                    Status(StorylineIds.DriverReputation) != TaskStatus.Success && endings.Any(ending => ending.EndingId == Savior && ending.State is not ("LockedOut" or "Achieved")),
                "labyrinth" => open && Status(StorylineIds.LabyrinthReport) != TaskStatus.Success,
                "case" => step != null && choice == "Undecided",
                "rfid" => advisory.StepIds.Count > 0 && Active(advisory.StepIds[0]),
                "hangover" => step != null && !IsFinished(SideStatus(side!)),
                "trust" or "batya-trust" => open && side != null,
                "blue" => step != null && !advisory.StepIds.Any(stepId => Status(stepId) == TaskStatus.Success),
                "reserve" => advisory.StepIds.Count > 0 && step != null && Status(advisory.StepIds[0]) != TaskStatus.Success && advisory.StepIds.Skip(1).Any(stepId => !IsFinished(Status(stepId))),
                "streak" or "interchange" or "shoreline" or "loot" => step != null && Status(step) == TaskStatus.Started,
                _ => step != null
            };
            if (!show) continue;
            results.Add(new StoryActiveHazardDto(
                HazardId: advisory.AdvisoryId,
                Severity: advisory.Severity,
                Category: advisory.Category,
                ChapterId: advisory.ChapterId,
                ChapterName: chapter?.Name ?? "General",
                StepId: step,
                MapId: advisory.MapId,
                RelatedSideTaskId: side,
                Title: advisory.Title,
                Message: advisory.Message));
        }
        return results;
    }
}
