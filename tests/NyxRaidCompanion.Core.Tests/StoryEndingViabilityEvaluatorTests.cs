using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using Xunit;
using static NyxRaidCompanion.Core.Story.StoryEndingViabilityEvaluator;

namespace NyxRaidCompanion.Core.Tests;

public sealed class StoryEndingViabilityEvaluatorTests
{
    private const string Arrs = "68588ee109509e9fa1045b38";
    private const string Batya = "68caba4119f13a8d1b0ad3ac";
    private readonly Dictionary<string, int> _steps = [];
    private readonly Dictionary<string, int> _variables = [];
    private readonly Dictionary<string, string> _items = [];
    private readonly HashSet<string> _achieved = [];
    private static StoryIndexResponseDto Index()
    {
        var major = Enumerable.Range(1, 9).Select(i => new StoryEvidenceItemDto($"var{i}", $"item{i}", "Evidence", "Major", i == 1, "chapter", "Chapter", i == 1 ? Arrs : i == 2 ? Batya : null, null)).ToArray();
        var endings = new[] { Savior, Survivor, Debtor, Fallen }.Select(id => new StoryEndingDto(id, id, id, "", "final" + id, [], [])).ToArray();
        return new("1", "v", "en", default, [new("chapter", 0, "Chapter", "", 0, 0, [], [])], endings, new("major", 8, "minor", major, []),
        [new("item1", "Tape", null, null, [], true, "Major", null, null, [])], [], [], [], [],
        [new("arrs","chapter",[Arrs],null,"Critical","TapeOrder","",""),new("skier","chapter",[],null,"Critical","SideTaskLockout","",""),
 new("streak","chapter",["combat"],null,"Warning","NoDeathStreak","","")]);
    }
    private StoryEvaluation Run() => Evaluate(Index(), new(_steps, _steps, _variables, _items, _achieved, new HashSet<string>(), 0, 0, 0));
    private StoryEndingLiveStatusDto Ending(string id) => Run().EndingStates.Single(e => e.EndingId == id);

    [Fact]
    public void DuplicateEvidenceAndTapeIdsCountOnce()
    {
        var index = Index();
        var major = index.EvidenceCatalog.MajorItems;
        index = index with
        {
            EvidenceCatalog = index.EvidenceCatalog with { MajorItems = [.. major, major[0] with { VariableId = "VAR1" }] },
            Tapes = [index.Tapes[0], index.Tapes[0] with { TapeId = "ITEM1" }]
        };
        _variables["var1"] = 1;
        var result = Evaluate(index, new(_steps, _steps, _variables, _items, _achieved, new HashSet<string>(), 0, 0, 0));
        Assert.Equal(1, result.MajorEvidenceDelivered);
        Assert.Equal("Delivered", result.EvidenceStates["VAR1"]);
        Assert.Single(result.TapeStates);
        Assert.Equal("Delivered", result.TapeStates["ITEM1"]);
    }

    [Theory]
    [InlineData("rfid")]
    [InlineData("reserve")]
    public void EmptyAdvisoryStepsDoNotTriggerHazards(string id)
    {
        var index = Index();
        index = index with { Advisories = [index.Advisories[0] with { AdvisoryId = id, StepIds = [] }] };
        Assert.Empty(Evaluate(index, new(_steps, _steps, _variables, _items, _achieved, new HashSet<string>(), 0, 0, 0)).ActiveHazards);
    }

    [Theory]
    [InlineData("68dc255a8d8c1b4d15d35d83", 3, Survivor)]
    [InlineData("690e6ae5b52cfb6764b616eb", 1, Fallen)]
    [InlineData("68e7e8eb34adb6ab4b111312", 4, Debtor)]
    [InlineData("69202c395daf7b6fe481c559", 1, Debtor)]
    public void DecisionsCommitToOneEnding(string variable, int value, string ending)
    {
        _variables[variable] = value;
        Assert.All(Run().EndingStates, x => Assert.Equal(x.EndingId == ending ? "ActiveRoute" : "LockedOut", x.State));
    }

    [Theory]
    [InlineData(Savior)]
    [InlineData(Survivor)]
    [InlineData(Debtor)]
    [InlineData(Fallen)]
    public void AchievementsAndFinalesTakePrecedence(string ending)
    {
        _variables["68dc255a8d8c1b4d15d35d83"] = 2;
        Assert.Equal("ActiveRoute", Ending(Savior).State);
        _steps["final" + ending] = 4;
        Assert.Equal("Achieved", Ending(ending).State);
        _steps.Clear();
        _achieved.Add(ending);
        Assert.Equal("Achieved", Ending(ending).State);
    }

    [Fact]
    public void CaseSetsCost()
    {
        Assert.Equal("Undecided", Run().ArmoredCaseChoice);
        _steps["68cd7d6d9510d63fdb05a76a"] = 4;
        Assert.Equal(500_000_000, Ending(Survivor).EstimatedRoubleCost);
        _steps.Clear();
        _variables["68d82af444abe9f4e6f8fbaf"] = 1;
        Assert.Equal("KeptForSelf", Run().ArmoredCaseChoice);
        _steps["679cdee4ce3a208fee0ad657"] = 4;
        Assert.Equal(300_000_000, Ending(Survivor).EstimatedRoubleCost);
    }

    [Fact]
    public void TwoExclusiveLossesCloseSavior()
    {
        Assert.Equal(1, Ending(Savior).MajorEvidenceMargin);
        _steps[Arrs] = 5;
        Assert.Equal(0, Ending(Savior).MajorEvidenceMargin);
        Assert.Equal("AtRisk", Ending(Savior).State);
        _steps[Batya] = 5;
        Assert.Equal(-1, Ending(Savior).MajorEvidenceMargin);
        Assert.Equal("LockedOut", Ending(Savior).State);
        _variables["var1"] = 1;
        Assert.Equal(1, Run().MajorEvidenceLost);
        _items["item2"] = "Completed";
        Assert.Equal(0, Run().MajorEvidenceLost);
    }

    [Theory]
    [InlineData(null, 0, "Missing", "Missing")]
    [InlineData("InInventory", 0, "NeedsInteract", "InInventory")]
    [InlineData("Completed", 0, "ReadyToDeliver", "Listened")]
    [InlineData("Completed", 1, "Delivered", "Delivered")]
    public void TapeEvidenceLifecycle(string? value, int delivered, string evidence, string tape)
    {
        if (value != null) _items["item1"] = value;
        _variables["var1"] = delivered;
        var result = Run();
        Assert.Equal(evidence, result.EvidenceStates["var1"]);
        Assert.Equal(tape, result.TapeStates["item1"]);
        Assert.Equal(delivered, result.MajorEvidenceDelivered);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(2, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(0, 2, true)]
    [InlineData(0, 3, true)]
    [InlineData(4, 2, false)]
    [InlineData(5, 2, false)]
    public void SkierWarningRequiresAnOpenChoice(int skier, int ticket, bool expected)
    {
        _steps[SkierTask] = skier;
        _steps["68da33fe00868edcb6025ac4"] = ticket;
        Assert.Equal(expected, Run().ActiveHazards.Any(h => h.HazardId == "skier"));
        _steps["68e9156369a053d132045c56"] = 4;
        Assert.DoesNotContain(Run().ActiveHazards, h => h.HazardId == "skier");
    }

    [Fact]
    public void WarningsFollowCurrentProgress()
    {
        Assert.Empty(Run().ActiveHazards);
        _steps[SkierTask] = 1;
        Assert.Equal("skier", Assert.Single(Run().ActiveHazards).HazardId);
        _steps["chapter"] = 2;
        _steps["combat"] = 2;
        Assert.Equal(3, Run().ActiveHazards.Count);
        _steps["6914d59b1bd36f988e0d95bc"] = 4;
        _steps["combat"] = 4;
        _steps[SkierTask] = 4;
        Assert.Empty(Run().ActiveHazards);
        Assert.Equal("LockedOut", Ending(Savior).State);
        Assert.NotEmpty(Ending(Savior).Reasons);
    }

    private StoryProfileSnapshot Profile(params string[] inventory) => new(_steps, _steps, _variables, _items, _achieved, inventory.ToHashSet(), 0, 0, 0);

    [Theory]
    [InlineData(StorylineIds.LabFolderTpl)]
    [InlineData(StorylineIds.GnezdoTapeTpl)]
    [InlineData(StorylineIds.BoreasTapeTpl)]
    public void FailingVisitDoesNotLoseLooseMinorEvidence(string tpl)
    {
        var index = Index();
        var item = new StoryEvidenceItemDto("loose", tpl, "Clue", "Minor", false, "chapter", "Chapter", "visit", null);
        index = index with { EvidenceCatalog = index.EvidenceCatalog with { MinorItems = [item] } };
        _steps["visit"] = 5;
        Assert.False(HasExclusiveSource(item));
        Assert.Equal("Missing", Evaluate(index, Profile()).EvidenceStates["loose"]);
        Assert.Equal("NeedsInteract", Evaluate(index, Profile(tpl)).EvidenceStates["loose"]);
        _variables["loose"] = 1;
        var delivered = Evaluate(index, Profile());
        Assert.Equal("Delivered", delivered.EvidenceStates["loose"]);
        Assert.Equal(1, delivered.MinorEvidenceDelivered);
        Assert.Equal(0, delivered.MajorEvidenceDelivered);
    }

    [Theory]
    [InlineData(StorylineIds.DriverReputation)]
    [InlineData(StorylineIds.FenceReputation)]
    public void FailedReputationClosesSavior(string step)
    {
        _steps[step] = 5;
        Assert.Equal("LockedOut", Ending(Savior).State);
        Assert.Equal("Achievable", Ending(Survivor).State);
    }

    [Fact]
    public void SystemNameIdentifiesAchievedEndingAfterFinaleStarts()
    {
        var index = Index();
        index = index with { Endings = [index.Endings[0] with { SystemName = "rescue" }] };
        _steps["final" + Savior] = 2;
        Assert.Equal("ActiveRoute", Assert.Single(Evaluate(index, Profile()).EndingStates).State);
        _achieved.Add("rescue");
        Assert.Equal("Achieved", Assert.Single(Evaluate(index, Profile()).EndingStates).State);
    }

    [Theory]
    [InlineData("labyrinth", StorylineIds.LabyrinthReport)]
    [InlineData("read", "item")]
    [InlineData("case", StorylineIds.GiveCaseToPrapor)]
    [InlineData("rfid", "first")]
    [InlineData("hangover", StorylineIds.Hangover)]
    [InlineData("trust", StorylineIds.MakeAmends)]
    [InlineData("batya-trust", StorylineIds.MakeAmendsAlternate)]
    [InlineData("arrs", StorylineIds.ArrsFlashDrive)]
    [InlineData("batya", StorylineIds.BatyaReport)]
    [InlineData("blue", "second")]
    [InlineData("reserve", "second")]
    [InlineData("interchange", "first")]
    [InlineData("shoreline", "first")]
    [InlineData("loot", "first")]
    public void AdvisoryClearsWhenItsSpecificRiskEnds(string id, string resolution)
    {
        var index = Index() with { Advisories = [new(id, "chapter", ["first", "second"], null, "Warning", "Risk", "", "")] };
        _steps["chapter"] = 2;
        _steps["first"] = 2;
        if (id == "rfid") _steps["second"] = 2;
        if (id == "read") _items["item"] = "InInventory";
        if (id is "trust" or "batya-trust") _steps[resolution] = 2;
        var hazard = Assert.Single(Evaluate(index, Profile()).ActiveHazards);
        Assert.Equal(id, hazard.HazardId);
        if (id is "trust" or "batya-trust" or "hangover") Assert.Equal(resolution, hazard.RelatedSideTaskId);
        if (id == "read") _items["item"] = "Completed";
        else _steps[resolution] = id is "interchange" or "shoreline" or "loot" ? 3 : 4;
        Assert.Empty(Evaluate(index, Profile()).ActiveHazards);
    }

    [Fact]
    public void ReserveReadAndCaseInsensitiveStatusesEvaluateEdgeCasesCleanly()
    {
        // Reserve advisory clears once the first step succeeds (even while second is active) or when only one step is configured
        var reserveIndex = Index() with { Advisories = [new("reserve", "chapter", ["first", "second"], null, "Warning", "Risk", "", "")] };
        _steps["chapter"] = 2;
        _steps["first"] = 4;
        _steps["second"] = 2;
        Assert.Empty(Evaluate(reserveIndex, Profile()).ActiveHazards);

        var singleStepReserve = Index() with { Advisories = [new("reserve", "chapter", ["first"], null, "Warning", "Risk", "", "")] };
        _steps["first"] = 2;
        Assert.Empty(Evaluate(singleStepReserve, Profile()).ActiveHazards);

        // Read advisory stays active while at least one completable item is InInventory
        var readIndex = Index() with { Advisories = [new("read", "chapter", ["first"], null, "Tip", "TapeOrder", "", "")] };
        _items["item-done"] = "Completed";
        _items["item-held"] = "InInventory";
        Assert.Single(Evaluate(readIndex, Profile()).ActiveHazards);
        _items["item-held"] = "Completed";
        Assert.Empty(Evaluate(readIndex, Profile()).ActiveHazards);

        // Contextual per-chapter read tip binds to the chapter owning the unread InInventory tape and omits unrelated chapters
        var chapterA = new StoryChapterDto("ch-a", 0, "Chapter A", "", 1, 1, [], []);
        var chapterB = new StoryChapterDto("ch-b", 1, "Chapter B", "", 1, 1, [], []);
        var tapeA = new StoryTapeDto("tape-a", "Crash Recording", "ch-a", "Chapter A", ["step-a"], false, "Minor", null, null, []);
        var contextualReadIndex = Index() with
        {
            Chapters = [chapterA, chapterB],
            Tapes = [tapeA],
            Advisories = [new("read", "general", [], null, "Tip", "TapeOrder", "Play tapes and read documents", "Open recordings in stash.")],
        };
        _items["tape-a"] = "InInventory";
        var contextualHazard = Assert.Single(Evaluate(contextualReadIndex, Profile()).ActiveHazards);
        Assert.Equal("ch-a", contextualHazard.ChapterId);
        Assert.Equal("step-a", contextualHazard.StepId);
        Assert.Contains("Crash Recording", contextualHazard.Message);
        _items.Remove("tape-a");

        // Case-insensitive StepStatuses and AchievedEndingIds
        var upperSteps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            [("final" + Savior).ToUpperInvariant()] = 2,
        };
        var upperAchieved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Savior.ToUpperInvariant() };
        var snapshot = new StoryProfileSnapshot(upperSteps, upperSteps, _variables, _items, upperAchieved, new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0, 0, 0);
        var evaluated = Evaluate(Index(), snapshot);
        Assert.Equal("Achieved", evaluated.EndingStates.Single(e => e.EndingId == Savior).State);
    }
}
