using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class StorylineEngineTests
{
    private readonly JsonUtil _json = CreateJsonUtil();
    private readonly TemplateTable _table = (TemplateTable)RuntimeHelpers.GetUninitializedObject(typeof(TemplateTable));
    private readonly StoryLocalizationResolver _locale = new();
    private readonly StoryAdvisoriesCatalog _catalog = new();
    private StoryIndexProvider Provider() => new(_table, _json, _locale, new(_locale, new(_locale), _catalog));

    private sealed class LocalDatabaseFactAttribute : FactAttribute
    {
        public LocalDatabaseFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NYX_STORY_DATABASE"))) Skip = "Set NYX_STORY_DATABASE to run the local SPT contract.";
        }
    }

    [LocalDatabaseFact]
    [Trait("Category", "LocalSptDb")]
    public void LocalDatabaseContract()
    {
        var root = Environment.GetEnvironmentVariable("NYX_STORY_DATABASE");
        Assert.False(string.IsNullOrEmpty(root));
        foreach (var key in new[] { "Quests", "MainQuests", "MainQuestNotes", "Dialogue", "VariableGroups", "QuestVariables", "Tapes", "Endings" })
        {
            var field = typeof(TemplateTable).GetProperty(key)!;
            field.SetValue(_table, _json.Deserialize(File.ReadAllText(Path.Combine(root, "templates", char.ToLowerInvariant(key[0]) + key[1..] + ".json")), field.PropertyType));
        }
        var english = _json.Deserialize<GlobalLocaleDictionary>(File.ReadAllText(Path.Combine(root, "locales", "global", "en.json")));
        var (locales, names) = CatalogFixtures.CreateNames(_table, english);
        var text = new TaskLocaleTextResolver(locales, _table);
        const string debut = "5936d90786f7742b1420ba5b";
        Assert.Equal("Eliminate Scavs on Woods, Ground Zero, Interchange, or Customs",
            text.ObjectiveTextOrNull(debut, "5967379186f77463860dadd6"));
        Assert.False(string.IsNullOrWhiteSpace(text.TaskDescriptionOrNull(debut)));
        var rewards = new TaskIndexRewardExtractor(names, new TraderLocaleResolver(locales), new HideoutLocaleResolver(locales), new SkillDisplayNameResolver(names));
        var locale = new StoryLocalizationResolver(locales);
        var provider = new StoryIndexProvider(_table, _json, locale, new(locale, new(locale), _catalog, rewards));
        var index = provider.Get();
        Assert.All(index.Endings, e => Assert.All(e.Consequences, t => Assert.NotEmpty(t)));
        Assert.Contains(index.Tapes.SelectMany(t => t.Subtitles), s => s.Text.Length > 0);
        Assert.All(index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems), i =>
        {
            Assert.NotEqual(i.ItemTpl, i.Name);
            Assert.NotNull(i.SourceStepId);
        });
        Assert.Same(index, provider.Get());
        locales.Refresh();
        Assert.NotSame(index, provider.Get());
        Assert.Same(provider.Get(), provider.Get());
        var statuses = new Dictionary<string, int>();
        var snapshot = new StoryProfileSnapshot(statuses, new Dictionary<string, int>(), new Dictionary<string, int>(),
            new Dictionary<string, string>(), new HashSet<string>(), new HashSet<string>(), 0, 0, 0);
        foreach (var advisory in index.Advisories.Where(a => a.Category is "NoScavKill" or "TerminalReset" or "NoDeathStreak" or "InventorySpace" || a.AdvisoryId == "batya"))
        {
            statuses.Clear();
            var id = advisory.AdvisoryId is "batya" or "labyrinth" ? advisory.ChapterId! : advisory.StepIds[0];
            statuses[id] = 2;
            Assert.Contains(StoryEndingViabilityEvaluator.Evaluate(index, snapshot).ActiveHazards, h => h.HazardId == advisory.AdvisoryId);
            statuses[id] = 4;
            Assert.DoesNotContain(StoryEndingViabilityEvaluator.Evaluate(index, snapshot).ActiveHazards, h => h.HazardId == advisory.AdvisoryId);
        }
        provider.Invalidate();
        Assert.NotSame(index, provider.Get());
        Assert.Equal(index.StoryIndexVersion, provider.Get().StoryIndexVersion);
        var task = EventTaskPipelineIntegrationTests.CreateIndexTask(null) with { TaskId = StoryEndingViabilityEvaluator.SkierTask };
        var tree = EventTaskPipelineIntegrationTests.CreateTreeBuilder(provider).BuildTreeFromIndex(
            new TaskIndexResponseDto(index.ApiVersion, "tree", "", 0, new(1, 0, 0), [task]), 0);
        var branch = Assert.Single(Assert.Single(tree.Traders).Tasks);
        Assert.Contains(branch.StoryImpacts!, x => x.ImpactKind == "FailsStoryStep");
        Assert.All(_catalog.Entries.SelectMany(x => x.StepIds), id => Assert.Contains(index.Chapters.SelectMany(c => c.Steps), step => step.StepId == id));
        Assert.Equal(10, index.Chapters.Count);
        Assert.Equal(4, index.Endings.Count);
        Assert.Equal(4, index.DecisionForks.Count);
        Assert.Equal(18, index.Tapes.Count);
        Assert.Equal(9, index.EvidenceCatalog.MajorItems.Count);
        Assert.Equal(36, index.EvidenceCatalog.MinorItems.Count);
        Assert.All(index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems), x => Assert.NotEmpty(x.ItemTpl));
        Assert.Contains(index.EvidenceCatalog.MajorItems, x => x.SourceStepId == "68588ee109509e9fa1045b38");
        Assert.All(index.Chapters.SelectMany(c => c.Steps).SelectMany(s => s.FailTriggers), f => Assert.DoesNotContain("the linked step", f.Summary, StringComparison.OrdinalIgnoreCase));
        var impacts = provider.GetSideTaskImpactsByTaskId();
        Assert.Same(impacts, provider.GetSideTaskImpactsByTaskId());
        Assert.True(impacts.ContainsKey(StoryEndingViabilityEvaluator.SkierTask.ToUpperInvariant()));
        foreach (var id in new[] { StoryEndingViabilityEvaluator.SkierTask, "69c2a2d004de49c8f0055a3d", "6391d90f4ed9512be67647df", "625d700cc48e6c62a440fab5" }) Assert.Contains(id, impacts.Keys);
    }

    [Fact]
    public void GameLocaleTextIsVerbatim()
    {
        var source = JsonSerializer.Deserialize<JsonElement>("""{"localization":{"en":{"key":"Gate 3 / Main Gate / Dossier"}}}""");
        Assert.Equal("Gate 3 / Main Gate / Dossier", _locale.Text("key", source));
    }

    [Fact]
    public void ArrayEdgesResolveMapsFromLocationsOverridesAndSignals()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        var data = new StoryData(new()
        {
            ["ch"] = Node("""{"conditions":{"AvailableForFinish":[{"target":["","step"]}]}}"""),
            ["step"] = Node("""
            {"location":"any","conditions":{"AvailableForFinish":[
              {"id":"a","conditionType":"CounterCreator","counter":{"conditions":[{"conditionType":"Location","target":["factory4_night","factory4_day","woods","any"]}]}},
              {"id":"b","conditionType":"CounterCreator","counter":{"conditions":[{"conditionType":"VisitPlace","target":["office"]}]}},
              {"id":"c","conditionType":"LeaveItemAtLocation","zoneIds":["office"],"target":["key"]},
              {"id":"d","conditionType":"HandoverItem","target":["key"]},
              {"id":"e","conditionType":"FindItem","target":["key"]},
              {"id":"f","conditionType":"ExitName","target":["Gate 3"]},
              {"id":"g","conditionType":"VisitPlace","target":"unknown"}
            ]},"localization":{"en":{"g":"Explore Shoreline"}}}
            """)
        }, Node("""{"chapters":[{"ChapterId":"ch"}]}"""), default, [], default, [], default, []);
        var maps = new MapLocaleResolver(CatalogFixtures.CreateNames(_table, null).Item1);
        var overrides = TaskMapOverrideCatalog.CreateForTests(new()
        {
            Version = 1,
            TokenOverrides = new Dictionary<string, IReadOnlyList<string>> { ["office"] = ["laboratory"] }
        });
        var signals = SptLocationMapSignalCatalog.CreateForTests(
            extractToMaps: new Dictionary<string, IReadOnlyList<string>> { ["Gate 3"] = ["factory4_night"] },
            taskItemTplToMaps: new Dictionary<string, IReadOnlyList<string>> { ["key"] = ["woods"] });
        var builder = new StoryIndexBuilder(_locale, new(_locale), _catalog, mapLocale: maps, mapAssigner: new(new(overrides, signals, maps), maps));
        var step = Assert.Single(Assert.Single(builder.Build(data).Chapters).Steps);
        Assert.Equal(MapSource.MultipleMaps, step.Map?.Source);
        var objectives = step.Objectives;
        var multi = Assert.IsType<MapRefDto>(objectives[0].Map);
        Assert.Null(multi.Id);
        Assert.Null(multi.Name);
        Assert.Equal(MapSource.MultipleMaps, multi.Source);
        Assert.Equal(["factory4_day", "woods"], multi.Ids);
        Assert.Equal(2, multi.Names!.Count);
        Assert.All(multi.Names, name => Assert.NotEmpty(name));
        Assert.Equal("laboratory", objectives[1].Map?.Id);
        Assert.Equal("laboratory", objectives[2].Map?.Id);
        Assert.Null(objectives[3].Map);
        Assert.Equal("woods", objectives[4].Map?.Id);
        Assert.Equal("factory4_day", objectives[5].Map?.Id);
        Assert.Equal("shoreline", objectives[6].Map?.Id);
    }

    [Fact]
    public void ProfileIdsIgnoreCaseAndUnlockOrderDoesNotAffectVersion()
    {
        const string id = "68d82af444abe9f4e6f8fbaf";
        const string other = "68d82af444abe9f4e6f8fbaa";
        var index = Provider().Get();
        var pmc = new PmcData
        {
            Variables = new() { [new(id)] = 1 },
            CompletableItems = new() { [new(id)] = true },
            QuestNotes = new() { [new(id)] = true, [new(other)] = true },
            UnlockedLocations = ["woods", "factory4_night", "factory4_day"]
        };
        StoryStatusResponseDto Build() => ProfileStoryStatusSnapshotProvider.Build(index, new((id, pmc)));
        var first = Build();
        Assert.Equal(1, first.Variables[id.ToUpperInvariant()]);
        Assert.Equal("Completed", first.CompletableItems[id.ToUpperInvariant()]);
        Assert.Equal(["factory4_day", "woods"], first.UnlockedLocations);
        Assert.Equal([other, id], first.UnlockedNoteIds);
        pmc.QuestNotes = new() { [new(other)] = true, [new(id)] = true };
        pmc.UnlockedLocations = ["factory4_day", "woods"];
        Assert.Equal(first.StoryStatusVersion, Build().StoryStatusVersion);
        pmc.UnlockedLocations = ["woods"];
        Assert.NotEqual(first.StoryStatusVersion, Build().StoryStatusVersion);
    }

    [Fact]
    public void BuildsLocalizedStepsAndIgnoresMissingReferences()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        var data = new StoryData(new()
        {
            ["ch"] = Node("""{"localization":{"en":{"ch name":"Chapter"}},"conditions":{"AvailableForFinish":[{"target":"gone"},{"target":"stub"},{"target":"step","isFinisher":true},{"target":"counter_step"}]}}"""),
            ["stub"] = Node("{}"),
            ["step"] = Node("""
        {
          "location":"5714dbc024597771384a510d",
          "conditions":{"AvailableForFinish":[{"id":"a","conditionType":"CompletableItem","target":"tape"}],"Fail":[{"conditionType":"Quest","target":"side","status":[4]}]},
          "localization":{"en":{"a":"Listen","a_hint":"In stash","n questNoteText":"New clue"}},
          "notes":{"Success":"n"}
        }
        """),
            ["counter_step"] = Node("""
        {
          "location":"any",
          "traderId":"67f7af56c117b6140af2a607",
          "conditions":{"AvailableForFinish":[
            {"id":"b","value":0,"conditionType":"CounterCreator","counter":{"conditions":[{"conditionType":"Location","target":["5b0fc42d86f7744a585f9105"]}]}},
            {"id":"c","conditionType":"HandoverItem","target":["item_a","item_b"],"value":2}
          ]},
          "localization":{"en":{"b":"Inspect Labs","c":"Deliver parts"}}
        }
        """),
            ["side"] = Node("""{"localization":{"en":{"side name":"Side task"}}}""")
        }, Node("""{"chapters":[{"ChapterId":"ch"}]}"""),
        Node("""{"elements":[{"Lines":[{"Actions":[{"type":"SetVariable","saveScope":"Profile","variableId":"v"}],"Trigger":{"Conditions":[{"completableItemId":"tape"}]}}]}]}"""),
        [Node("""{"id":"68e7f5b31005ee5e080a9809","variables":["v"]}""")], default, [Node("""{"id":"tape","subtitles":[{"id":"caption","start":0,"end":2.5}]}""")], default, []);
        var builder = new StoryIndexBuilder(_locale, new(_locale), _catalog);
        var index = builder.Build(data);
        var steps = Assert.Single(index.Chapters).Steps;
        Assert.Equal(2, steps.Count);
        var step = steps[0];
        Assert.True(step.IsFinisher);
        Assert.Equal("interchange", step.Map?.Id);
        Assert.Equal("Interchange", step.Map?.Name);
        Assert.Equal("Listen", step.Title);
        Assert.Equal("In stash", Assert.Single(step.Objectives).HintText);
        Assert.Equal("Exact", Assert.Single(Assert.Single(step.Objectives).RequiredItems).TargetMatch);
        Assert.Equal("New clue", Assert.Single(step.Notes).Text);
        var counterStep = steps[1];
        Assert.Equal("", counterStep.TraderName);
        Assert.Equal(1, counterStep.Objectives[0].RequiredCount);
        Assert.Equal("laboratory", counterStep.Map?.Id);
        Assert.Equal("laboratory", counterStep.Objectives[0].Map?.Id);
        Assert.Equal("AnyOf", Assert.Single(counterStep.Objectives[1].RequiredItems).TargetMatch);
        var tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ProfileRequiredItemInventorySnapshotProvider.AddStoryTemplateIds(index, tracked);
        Assert.Contains("tape", tracked);
        Assert.Contains("item_a", tracked);
        Assert.Contains("item_b", tracked);
        Assert.Equal("Side task", Assert.Single(index.SideTaskImpacts).SideTaskTitle);
        Assert.Equal("step", Assert.Single(index.EvidenceCatalog.MajorItems).SourceStepId);
        var failure = Assert.Single(step.FailTriggers);
        Assert.Equal("EvidenceLoss", failure.Severity);
        Assert.Equal("v", Assert.Single(failure.AffectedEvidenceIds));
        Assert.True(Assert.Single(index.Tapes).IsKermanEvidence);
        Assert.Equal(2.5, Assert.Single(index.Tapes[0].Subtitles).End);
        Assert.Equal(index.StoryIndexVersion, builder.Build(data).StoryIndexVersion);
    }

    [Fact]
    public void AdvisoryIdsAreUniqueAndBoundToFullStepIds()
    {
        Assert.True(_catalog.Entries.Count >= 13);
        Assert.Distinct(_catalog.Entries.Select(x => x.AdvisoryId));
        Assert.All(_catalog.Entries.SelectMany(x => x.StepIds), id => Assert.True(MongoId.IsValidMongoId(id)));
        Assert.All(
            _catalog.Entries.Where(x => !string.IsNullOrWhiteSpace(x.MapId)),
            advisory => Assert.Equal(MapIdentityRegistry.TryResolveCanonicalId(advisory.MapId), advisory.MapId));
    }

    [Fact]
    public async Task RoutesReturnSnapshotAndCompactResponse()
    {
        const string id = "68d82af444abe9f4e6f8fbaf";
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var pmc = new PmcData { Variables = new() { [new(id)] = 1 }, CompletableItems = new() { [new(id)] = true }, Ending = new() { Achieved = [StoryEndingViabilityEvaluator.Savior] } };
        var profiles = new Dictionary<MongoId, SptProfile> { [new(id)] = new() { CharacterData = new Characters { PmcData = pmc } } };
        using var temp = new TempTestDirectory();
        var selection = new ProfileSelectionService(() => profiles, new ActiveProfileTracker(null!), new SelectedProfileStore(logger, temp.FilePath("profile.json")));
        var index = Provider();
        await using var services = new ServiceCollection()
            .AddSingleton(index)
            .AddScoped(_ => new ProfileStoryStatusSnapshotProvider(index, new()))
            .AddScoped(_ => new SelectedPmcProfileResolver(selection))
            .BuildServiceProvider(validateScopes: true);
        async Task<JsonElement> Call(bool status, string known = "")
        {
            await using var scope = services.CreateAsyncScope();
            var context = CreateGetContext(scope.ServiceProvider, $"?profileId={id}&knownStoryStatusVersion={known}");
            var controller = new RaidBoardStoryController(logger) { ControllerContext = new ControllerContext { HttpContext = context } };
            if (status) await controller.GetStatusAsync(); else await controller.GetIndexAsync();
            Assert.Equal(200, context.Response.StatusCode);
            using var response = ReadResponseJson(context);
            return response.RootElement.Clone();
        }
        var first = await Call(false);
        var status = await Call(true);
        Assert.Equal(first.Str("storyIndexVersion"), status.Str("storyIndexVersion"));
        Assert.Equal("KeptForSelf", status.Str("armoredCaseChoice"));
        Assert.Equal("Completed", status.Field("completableItems").Str(id));
        var version = status.Str("storyStatusVersion");
        Assert.Equal(64, version.Length);
        var compact = await Call(true, version);
        Assert.True(compact.Flag("unchanged"));
        Assert.Equal(5, compact.EnumerateObject().Count());
        var ending = new StoryEndingDto(StoryEndingViabilityEvaluator.Savior, "Savior", "", "", "", [], []);
        var result = ProfileStoryStatusSnapshotProvider.Build(index.Get() with { Endings = [ending] }, new((id, pmc)));
        Assert.Equal("Achieved", Assert.Single(result.EndingStates).State);
    }

    [Fact]
    public void InvalidationRefreshesIndexAndSideTaskLookup()
    {
        var provider = Provider();
        var first = provider.Get();
        var impacts = provider.GetSideTaskImpactsByTaskId();
        Assert.Same(first, provider.Get());
        Assert.Same(impacts, provider.GetSideTaskImpactsByTaskId());
        provider.Invalidate();
        var updated = provider.Get();
        Assert.NotSame(first, updated);
        Assert.Equal(first.StoryIndexVersion, updated.StoryIndexVersion);
        Assert.NotSame(impacts, provider.GetSideTaskImpactsByTaskId());
    }

    private const string Tape = "68d82af444abe9f4e6f8fbaf";
    private const string FenceId = "579dc571d53a0658a154fbec";

    private StoryIndexResponseDto BuildCaseChapter(string decision = "Open_case_03")
    {
        static JsonElement Node(object value) => JsonSerializer.SerializeToElement(value);
        var unlock = new { Success = new[] { new { type = "LocationUnlock", target = "woods" } } };
        var chapterSteps = new[] { new { target = StorylineIds.GiveCaseToPrapor }, new { target = StorylineIds.BatyaReport } };
        var caseConditions = new
        {
            AvailableForFinish = new[] { new { id = "case", conditionType = "CompletableItem", target = Tape } },
            Fail = new[] { new { conditionType = "Quest", target = StorylineIds.MakeAmends, status = new List<int> { 4 } } }
        };
        var reportConditions = new
        {
            AvailableForFinish = new[]
            {
                new { id = "choice", conditionType = "GlobalVariableValue", target = StorylineIds.KermanChoice, value = 3 },
                new { id = "standing", conditionType = "TraderStanding", target = FenceId, value = 1 }
            }
        };
        var tasks = new Dictionary<string, JsonElement>
        {
            [StorylineIds.BatyaChapter] = Node(new { conditions = new { AvailableForFinish = chapterSteps } }),
            [StorylineIds.GiveCaseToPrapor] = Node(new { conditions = caseConditions, rewards = unlock }),
            [StorylineIds.BatyaReport] = Node(new { conditions = reportConditions }),
            [StorylineIds.MakeAmends] = Node(new { rewards = unlock })
        };
        var main = Node(new { chapters = new[] { new { ChapterId = StorylineIds.BatyaChapter } } });
        var choice = new { type = "SetVariable", saveScope = "Profile", variableId = StorylineIds.KermanChoice, value = 3 };
        object[] lines =
        [
            new { Id = "sky", ConfirmationKey = "Warning_Sky_05_accept" },
            new { Id = "refuse", ConfirmationKey = $"PopUpWarningconsequences_{decision}_refuse", Actions = new[] { choice } },
            new { Id = "accept", ConfirmationKey = $"PopUpWarningconsequences_{decision}_accept" }
        ];
        var dialogue = Node(new { elements = new[] { new { Trader = "Kerman", Lines = lines } } });
        var finale = new { id = StorylineIds.Savior, systemName = "rescue", conditions = new[] { new { target = StorylineIds.BatyaReport } } };
        var endings = Node(new { elements = new[] { finale } });
        var data = new StoryData(tasks, main, dialogue, [], default, [], endings, []);
        return new StoryIndexBuilder(_locale, new(_locale), _catalog).Build(data);
    }

    [Fact]
    public void CaseAndKermanForksLinkToStepsAndMutuallyExclusiveEndings()
    {
        var index = BuildCaseChapter();
        var sky = Assert.Single(index.DecisionForks, f => f.ForkId == "Warning_Sky_05");
        Assert.Equal(StorylineIds.GiveCaseToPrapor, sky.StepId);
        var kerman = Assert.Single(index.DecisionForks, f => f.StepId == StorylineIds.BatyaReport);
        Assert.Equal(kerman.ForkId, index.Chapters[0].Steps[1].DecisionForkId);
        var refuse = Assert.Single(kerman.Options, o => o.OptionId == "refuse");
        Assert.Equal(StorylineIds.KermanChoice, refuse.VariableId);
        Assert.Equal(3, refuse.VariableValue);
        Assert.Equal(StorylineIds.Survivor, Assert.Single(refuse.LeadsToEndingIds));
        Assert.Equal([StorylineIds.Savior, StorylineIds.Fallen, StorylineIds.Debtor], refuse.LocksOutEndingIds);
        var accept = Assert.Single(kerman.Options, o => o.OptionId == "accept");
        Assert.Equal(refuse.LocksOutEndingIds, accept.LeadsToEndingIds);
        Assert.Equal(refuse.LeadsToEndingIds, accept.LocksOutEndingIds);
    }

    [Fact]
    public void EndingLinksSystemNameToFinale()
    {
        var index = BuildCaseChapter();
        var ending = Assert.Single(index.Endings);
        Assert.Equal("Savior", ending.Title);
        Assert.Equal("rescue", ending.SystemName);
        Assert.Equal(StorylineIds.BatyaReport, ending.FinaleStepId);
    }

    [Fact]
    public void SideTaskLinksTrustConflictAndSharedLocationUnlock()
    {
        var index = BuildCaseChapter();
        Assert.Contains(index.SideTaskImpacts, i => i.SideTaskId == StorylineIds.MakeAmends && i.ImpactKind == "FailsStoryStep" && i.AffectedStepId == StorylineIds.BatyaReport);
        Assert.Contains(index.SideTaskImpacts, i => i.ImpactKind == "UnlocksStoryLocation" && i.AffectedStepId == StorylineIds.GiveCaseToPrapor);
        Assert.Contains(index.LocationUnlocks, u => u.SourceKind == "SideTask" && u.MapId == "woods" && u.ChapterId == StorylineIds.BatyaChapter);
    }

    [Fact]
    public void PopulatedProfileProjectsChapterProgressInventoryAndStanding()
    {
        var index = BuildCaseChapter();
        var pmc = new PmcData
        {
            Quests =
            [
                new() { StartTime = 0, StatusTimers = [], QId = new(StorylineIds.BatyaReport), Status = QuestStatusEnum.Started },
                new() { StartTime = 0, StatusTimers = [], QId = new(StorylineIds.GiveCaseToPrapor), Status = QuestStatusEnum.Success }
            ],
            Variables = new() { [new(StorylineIds.KermanChoice)] = 2 },
            TradersInfo = new() { [new(FenceId)] = new() { Standing = 0.75 } },
            Inventory = new()
            {
                Stash = "aaaaaaaaaaaaaaaaaaaaaaaa",
                Items = [new() { Id = new("bbbbbbbbbbbbbbbbbbbbbbbb"), Template = new(Tape), ParentId = "aaaaaaaaaaaaaaaaaaaaaaaa", SlotId = "hideout" }]
            }
        };
        var status = ProfileStoryStatusSnapshotProvider.Build(index, new((Tape, pmc)));
        var chapter = Assert.Single(status.Chapters);
        Assert.Equal(1, chapter.ActiveSteps);
        Assert.Equal(1, chapter.CompletedSteps);
        Assert.Equal("InInventory", status.CompletableItems[Tape]);
        Assert.Equal(0.75, status.FenceStanding);
        var progress = status.StepStatuses[StorylineIds.BatyaReport].ConditionProgress;
        Assert.Equal(2, progress["choice"].Current);
        Assert.Equal(3, progress["choice"].Target);
        Assert.Equal(0.75, progress["standing"].Current);
    }

    [Theory]
    [InlineData("For_hum_01", StorylineIds.Fallen, StorylineIds.Savior, StorylineIds.Debtor)]
    [InlineData("For_hum_01_continue", StorylineIds.Debtor, StorylineIds.Savior)]
    public void LaterKermanChoicesNarrowRemainingRoutes(string decision, string refused, params string[] accepted)
    {
        var fork = Assert.Single(BuildCaseChapter(decision).DecisionForks, f => f.StepId == StorylineIds.BatyaReport);
        var refuse = Assert.Single(fork.Options, o => o.OptionId == "refuse");
        var accept = Assert.Single(fork.Options, o => o.OptionId == "accept");
        Assert.Equal(refused, Assert.Single(refuse.LeadsToEndingIds));
        Assert.Equal(refused, Assert.Single(accept.LocksOutEndingIds));
        Assert.Equal(accepted, accept.LeadsToEndingIds);
        Assert.All(accepted, id => Assert.Contains(id, refuse.LocksOutEndingIds));
    }

    [Fact]
    public void LiveGlobalVariableQuestShowCounterOptionalAndVisibilityEvaluateAccurately()
    {
        const string varId = "68c15c231582be58295e06b6";
        const string stepId = "6895bf0872e2151e9e0a59fa";
        const string lockedStepId = "6895bf0872e2151e9e0a59fb";
        const string helperQuestId = "69bd688f14c985e64208896a";
        static JsonElement Node(string json) => JsonDocument.Parse(json).RootElement.Clone();
        var data = new StoryData(new Dictionary<string, JsonElement>
        {
            ["ch"] = Node($$$"""{"localization":{"en":{"ch name":"Tour"}},"conditions":{"AvailableForFinish":[{"target":"{{{stepId}}}"},{"target":"{{{lockedStepId}}}"}]}}"""),
            [stepId] = Node($$$"""
            {
              "location":"5714dbc024597771384a510d",
              "conditions":{"AvailableForFinish":[
                {"id":"talk","conditionType":"GlobalVariableValue","compareMethod":">=","target":"{{{varId}}}","value":1,"showCounter":false,"visibilityConditions":[]},
                {"id":"recon","conditionType":"Quest","target":"{{{helperQuestId}}}","status":[5],"visibilityConditions":[{"conditionType":"CompleteCondition","target":"talk"}]},
                {"id":"report","conditionType":"GlobalVariableValue","compareMethod":"==","target":"{{{varId}}}","value":3,"showCounter":false,"visibilityConditions":[{"conditionType":"CompleteCondition","target":"recon"}]},
                {"id":"visit","conditionType":"CounterCreator","value":3,"isNecessary":false,"visibilityConditions":[{"conditionType":"CompleteCondition","target":"talk"}]}
              ]},
              "localization":{"en":{"talk":"Talk to Ragman","recon":"Survive Interchange or visit 3 times","report":"Tell Ragman what you found","visit":"Visit Interchange"}}
            }
            """),
            [lockedStepId] = Node($$$"""
            {
              "location":"5714dbc024597771384a510d",
              "conditions":{"AvailableForFinish":[
                {"id":"future_talk","conditionType":"GlobalVariableValue","compareMethod":">=","target":"{{{varId}}}","value":1,"showCounter":false}
              ]},
              "localization":{"en":{"future_talk":"Future step"}}
            }
            """)
        }, Node("""{"chapters":[{"ChapterId":"ch"}]}"""), default, [], default, [], default, []);

        var index = new StoryIndexBuilder(_locale, new(_locale), _catalog).Build(data);
        var step = Assert.Single(index.Chapters).Steps[0];
        var talkObj = Assert.Single(step.Objectives, o => o.ConditionId == "talk");
        var reconObj = Assert.Single(step.Objectives, o => o.ConditionId == "recon");
        var reportObj = Assert.Single(step.Objectives, o => o.ConditionId == "report");
        var visitObj = Assert.Single(step.Objectives, o => o.ConditionId == "visit");

        Assert.Equal(">=", talkObj.CompareMethod);
        Assert.False(talkObj.ShowCounter);
        Assert.Equal([5], reconObj.RequiredStatuses);
        Assert.Equal(["talk"], reconObj.VisibilityConditionIds);
        Assert.Equal("==", reportObj.CompareMethod);
        Assert.False(reportObj.ShowCounter);
        Assert.Equal(["recon"], reportObj.VisibilityConditionIds);
        Assert.True(visitObj.IsOptional);
        Assert.True(visitObj.ShowCounter);

        // Active step with variable == 1 and helper quest Started (2): talk is complete, recon/report are not, and report does NOT show 1/3.
        var pmc = new PmcData
        {
            Quests =
            [
                new() { StartTime = 0, StatusTimers = [], QId = new(stepId), Status = QuestStatusEnum.Started, CompletedConditions = [] },
                new() { StartTime = 0, StatusTimers = [], QId = new(helperQuestId), Status = QuestStatusEnum.Started, CompletedConditions = [] }
            ],
            Variables = new() { [new(varId)] = 1 }
        };
        var live = ProfileStoryStatusSnapshotProvider.Build(index, new((Tape, pmc)));
        var stepLive = live.StepStatuses[stepId];
        Assert.Contains("talk", stepLive.CompletedConditionIds);
        Assert.DoesNotContain("recon", stepLive.CompletedConditionIds);
        Assert.DoesNotContain("report", stepLive.CompletedConditionIds);
        Assert.Equal(1, stepLive.ConditionProgress["talk"].Current);
        Assert.Equal(1, stepLive.ConditionProgress["talk"].Target);
        Assert.Equal(0, stepLive.ConditionProgress["report"].Current);
        Assert.Equal(1, stepLive.ConditionProgress["report"].Target);
        // Locked future step must NOT pre-check live variables.
        Assert.DoesNotContain("future_talk", live.StepStatuses[lockedStepId].CompletedConditionIds);

        // Once the hidden helper quest hits status 5 (Fail), recon completes live too.
        pmc.Quests[1].Status = QuestStatusEnum.Fail;
        var afterRecon = ProfileStoryStatusSnapshotProvider.Build(index, new((Tape, pmc)));
        Assert.Contains("recon", afterRecon.StepStatuses[stepId].CompletedConditionIds);
    }

    [Fact]
    public void CleansStoryMapsStubsPrefixesTerminalFinalesAndFailTriggers()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        const string tourStep = "69029e0aede95b6cf90c04f7";
        const string prefixStep = "68e2d8d52a2449612b06ac9b";
        const string siblingA = "679cdee4ce3a208fee0ad657";
        const string siblingB = "68cd7d6d9510d63fdb05a76a";
        const string emptyStub = "690de79555141933e30d98e8";
        const string terminalStep = StorylineIds.TerminalFinaleSavior;
        var data = new StoryData(new()
        {
            [StorylineIds.TourChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TourChapter}}} name":"Tour"}},
             "conditions":{"AvailableForFinish":[{"target":"{{{tourStep}}}"}]}}
            """),
            [tourStep] = Node("""
            {
              "location":"55f2d3fd4bdc2d5f408b4567",
              "conditions":{
                "AvailableForFinish":[
                  {"id":"handover","conditionType":"HandoverItem","target":["weapon"],"value":2},
                  {"id":"talk","conditionType":"GlobalVariableValue","target":"var1","value":1},
                  {"id":"find","conditionType":"FindItem","target":["weapon"],"value":2},
                  {"id":"visit","conditionType":"CounterCreator","value":3,"counter":{"conditions":[{"conditionType":"Location","target":["factory4_day"]}]}}
                ],
                "Fail":[
                  {"id":"f_tour","conditionType":"GlobalVariableValue","target":"v_tour"}
                ]
              },
              "localization":{"en":{"handover":"Hand over any weapon","talk":"Talk to Mechanic","find":"Find any weapon in raid","visit":"Visit Factory"}}
            }
            """),
            [StorylineIds.TicketChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TicketChapter}}} name":"The Ticket"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{prefixStep}}}"},
               {"target":"{{{siblingA}}}"},
               {"target":"{{{siblingB}}}"},
               {"target":"{{{emptyStub}}}"},
               {"target":"{{{terminalStep}}}","isFinisher":true}
             ]}}
            """),
            [prefixStep] = Node($$$"""
            {
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"p1","conditionType":"FindItem","target":["case"]}]},
              "localization":{"en":{"{{{prefixStep}}} name":"\"The Ticket\" - Objective: Unlock the armored case","p1":"Unlock the armored case"}}
            }
            """),
            [siblingA] = Node("""
            {
              "location":"5704e3c2d2720bac5b8b4567",
              "conditions":{"AvailableForFinish":[{"id":"sa1","conditionType":"CounterCreator","value":1}]},
              "localization":{"en":{"sa1":"Retrieve the armored case"}}
            }
            """),
            [siblingB] = Node($$$"""
            {
              "location":"5704e3c2d2720bac5b8b4567",
              "conditions":{
                "AvailableForFinish":[{"id":"sb1","conditionType":"CounterCreator","value":1}],
                "Fail":[
                  {"id":"fb1","conditionType":"Quest","target":"{{{siblingA}}}","status":[4]},
                  {"id":"fb2","conditionType":"GlobalVariableValue","target":"v1"},
                  {"id":"fb3","conditionType":"GlobalVariableValue","target":"v2"}
                ]
              },
              "localization":{"en":{"sb1":"Keep the armored case for yourself"}}
            }
            """),
            [emptyStub] = Node("""{"location":"any","conditions":{"AvailableForFinish":[]}}"""),
            [terminalStep] = Node("""
            {
              "location":"5704e554d2720bac5b8b456e",
              "conditions":{"AvailableForFinish":[
                {"id":"t_entry","conditionType":"CounterCreator","value":1},
                {"id":"t_card","conditionType":"HasItem","target":["card"],"value":1},
                {"id":"t_intercom","conditionType":"LocationTrigger","value":1},
                {"id":"t_armory","conditionType":"CounterCreator","value":1}
              ]},
              "localization":{"en":{
                "t_entry":"Arrive at the entrance pathway to the port Terminal",
                "t_card":"Bring the reprogrammed RFID card",
                "t_intercom":"Swipe the keycard at the intercom reader",
                "t_armory":"Locate the armory with the confiscated equipment"
              }}
            }
            """)
        }, Node($$$"""{"chapters":[{"ChapterId":"{{{StorylineIds.TourChapter}}}"},{"ChapterId":"{{{StorylineIds.TicketChapter}}}"}]}"""),
        default, [], default, [],
        Node($$$"""{"elements":[{"id":"{{{StorylineIds.Savior}}}","systemName":"EscapedFromTarkovForHumanity","conditions":[{"target":"{{{terminalStep}}}"}]}]}"""), []);

        var index = new StoryIndexBuilder(_locale, new(_locale), _catalog).Build(data);

        // Tour: non-map & generic FindItem don't inherit Factory, and Tour VariableChoice noise is suppressed
        var tour = Assert.Single(index.Chapters, c => c.ChapterId == StorylineIds.TourChapter);
        var tourBuiltStep = Assert.Single(tour.Steps);
        Assert.Null(tourBuiltStep.Objectives.Single(o => o.ConditionId == "handover").Map);
        Assert.Null(tourBuiltStep.Objectives.Single(o => o.ConditionId == "talk").Map);
        Assert.Null(tourBuiltStep.Objectives.Single(o => o.ConditionId == "find").Map);
        Assert.Equal("factory4_day", tourBuiltStep.Objectives.Single(o => o.ConditionId == "visit").Map?.Id);
        Assert.Empty(tourBuiltStep.FailTriggers);

        // The Ticket: 0-objective stub dropped, prefix stripped, sibling title resolved, dupes collapsed, Terminal finale named & mapped
        var ticket = Assert.Single(index.Chapters, c => c.ChapterId == StorylineIds.TicketChapter);
        Assert.Equal(4, ticket.Steps.Count);
        Assert.DoesNotContain(ticket.Steps, s => s.StepId == emptyStub);
        Assert.Equal("Unlock the armored case", ticket.Steps[0].Title);

        var keptStep = ticket.Steps.Single(s => s.StepId == siblingB);
        Assert.Equal(2, keptStep.FailTriggers.Count);
        Assert.Contains(keptStep.FailTriggers, f => f.Summary == "Completing Retrieve the armored case closes this step in The Ticket.");
        Assert.Single(keptStep.FailTriggers, f => f.TriggerKind == "VariableChoice");

        var finale = ticket.Steps.Single(s => s.StepId == terminalStep);
        Assert.Equal("Terminal Escape — Savior Route", finale.Title);
        Assert.Equal("shoreline", finale.Objectives.Single(o => o.ConditionId == "t_entry").Map?.Id);
        Assert.Null(finale.Objectives.Single(o => o.ConditionId == "t_card").Map);
        Assert.Equal("shoreline", finale.Objectives.Single(o => o.ConditionId == "t_intercom").Map?.Id);
        Assert.Equal("terminal", finale.Objectives.Single(o => o.ConditionId == "t_armory").Map?.Id);
        Assert.Equal(MapSource.MultipleMaps, finale.Map?.Source);
    }

    [Fact]
    public void FixesTicketShorelineEntryLabsRfidHiddenTitleTrustStateAndFunctionalTraders()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        const string entryStep = "67bdafa17c1ef7a64804319c";
        const string rfidStep = StorylineIds.RfidDevice;
        const string btrStep = StorylineIds.DriverReputation;
        const string kermanStep = "68e7e20801bd936405037bee";
        const string mechanicStep = "68e6a5b42a3fa47e9100c196";
        const string praporStep = "67c0970d2669b12ac6034baa";
        const string hiddenAlphaStep = "692d64d15848ea322008ffd1";
        const string lkTrustStep = "67bc798e612537def10eac17";

        var data = new StoryData(new()
        {
            [StorylineIds.TicketChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TicketChapter}}} name":"The Ticket"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{entryStep}}}"},
               {"target":"{{{rfidStep}}}"},
               {"target":"{{{btrStep}}}"},
               {"target":"{{{kermanStep}}}"},
               {"target":"{{{mechanicStep}}}"},
               {"target":"{{{praporStep}}}"},
               {"target":"{{{hiddenAlphaStep}}}"},
               {"target":"{{{lkTrustStep}}}"}
             ]}}
            """),
            [entryStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"5704e554d2720bac5b8b456e",
              "conditions":{"AvailableForFinish":[
                {"id":"e1","conditionType":"CounterCreator","value":1},
                {"id":"e2","conditionType":"LocationTrigger","value":1}
              ]},
              "localization":{"en":{"e1":"Arrive at the entrance pathway to the port Terminal","e2":"Swipe the keycard at the intercom reader"}}
            }
            """),
            [rfidStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"5b0fc42d86f7744a585f9105",
              "conditions":{
                "AvailableForFinish":[{"id":"r1","conditionType":"GlobalVariableValue","target":"v_rfid","value":1}],
                "Fail":[{"id":"f_rfid","conditionType":"CounterCreator","counter":{"conditions":[{"conditionType":"ExitStatus"}]}}]
              },
              "localization":{"en":{"r1":"Obtain an RFID card encryption device","r1_hint":"Mr. Kerman said the device can be found in the laboratories"}}
            }
            """),
            [btrStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"b1","conditionType":"TraderStanding","target":"656f0f98d80a697f855d34b1","value":1}]},
              "localization":{"en":{"b1":"Reach 0.4 reputation with BTR Driver"}}
            }
            """),
            [kermanStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"k1","conditionType":"GlobalVariableValue","target":"v_k","value":1}]},
              "localization":{"en":{"k1":"Talk to Mr. Kerman"}}
            }
            """),
            [mechanicStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"m1","conditionType":"Quest","target":"680000000000000000000001"}]},
              "localization":{"en":{"m1":"Wait for a response from Mechanic"}}
            }
            """),
            [praporStep] = Node("""
            {
              "traderId":"54cb50c76803fa8b248b4571",
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"p1","conditionType":"GlobalVariableValue","target":"v_p","value":1}]},
              "localization":{"en":{"p1":"Talk to Prapor"}}
            }
            """),
            [hiddenAlphaStep] = Node("""
            {
              "notDisplayedQuest":true,
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"h1","conditionType":"Quest","target":"680000000000000000000002"},
                {"id":"h2","conditionType":"FindItem","target":["alpha_tpl"]}
              ]},
              "localization":{"en":{"h2":"Secure container Alpha-1 with TerraGroup evidence"}}
            }
            """),
            [lkTrustStep] = Node($$$"""
            {
              "location":"any",
              "conditions":{
                "AvailableForFinish":[{"id":"l1","conditionType":"FindItem","target":["folder"]}],
                "Fail":[{"id":"f_lk","conditionType":"Quest","target":"{{{StorylineIds.LightkeeperTrustStateA}}}","status":[5]}]
              },
              "localization":{"en":{"l1":"Obtain Blue Folders"}}
            }
            """)
        }, Node($$$"""{"chapters":[{"ChapterId":"{{{StorylineIds.TicketChapter}}}"}]}"""), default, [], default, [], default, []);

        var maps = new MapLocaleResolver(CatalogFixtures.CreateNames(_table, null).Item1);
        var overrides = TaskMapOverrideCatalog.CreateForTests(new() { Version = 1 });
        var signals = SptLocationMapSignalCatalog.CreateForTests();
        var builder = new StoryIndexBuilder(_locale, new(_locale), _catalog, mapLocale: maps, mapAssigner: new(new(overrides, signals, maps), maps));
        var steps = Assert.Single(builder.Build(data).Chapters).Steps.ToDictionary(s => s.StepId);

        // #27 Shoreline entrance stays Shoreline (not Terminal locale hint), and drops placeholder Prapor
        Assert.Equal("shoreline", steps[entryStep].Objectives.Single(o => o.ConditionId == "e1").Map?.Id);
        Assert.Equal(string.Empty, steps[entryStep].TraderId);

        // #22 Labs RFID step keeps The Lab header map via RaidExitFail and resolves Mr. Kerman
        Assert.Equal("laboratory", steps[rfidStep].Map?.Id);
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.MrKerman, steps[rfidStep].TraderId);

        // Functional traders resolved on placeholder Prapor steps; real Prapor stays Prapor
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.BtrDriver, steps[btrStep].TraderId);
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.MrKerman, steps[kermanStep].TraderId);
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.Mechanic, steps[mechanicStep].TraderId);
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.Prapor, steps[praporStep].TraderId);

        // #51 hidden step gets real fallback title instead of "Complete the linked task"
        Assert.Equal("Secure container Alpha-1 with TerraGroup evidence", steps[hiddenAlphaStep].Title);

        // Internal Lightkeeper trust state target produces clear LightkeeperTrust copy
        var trustTrigger = Assert.Single(steps[lkTrustStep].FailTriggers);
        Assert.Equal("LightkeeperTrust", trustTrigger.TriggerKind);
        Assert.Equal("Losing Lightkeeper's trust closes this step in The Ticket.", trustTrigger.Summary);
    }

    [Fact]
    public void DropsSyntheticHiddenJoinFinishersPromotesSiblingFinisherAndFixesBatyaAndTourMaps()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        const string labyrinthChapter = "68e3a35002661eb2d30ce387";
        const string labStepA = "68e3a3d2ff05916c250a898b";
        const string labStepB = StorylineIds.LabyrinthReport;
        const string labHiddenJoin = "68ffdaf2853a782081039a16";
        const string tourTerminalRoad = "68c6a4ece3e3d7f69d0a5bd9";
        const string skiesLoyalty = "68f3de9e6ca382c0d101a5ea";

        var data = new StoryData(new()
        {
            [labyrinthChapter] = Node($$$"""
            {"localization":{"en":{"{{{labyrinthChapter}}} name":"The Labyrinth"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{labStepA}}}"},
               {"target":"{{{labStepB}}}"},
               {"target":"{{{labHiddenJoin}}}","isFinisher":true}
             ]}}
            """),
            [labStepA] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"la","conditionType":"CompletableItem","target":"note_a"}]},"localization":{"en":{"la":"Investigate BEAR squad"}}}"""),
            [labStepB] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"lb","conditionType":"CompletableItem","target":"note_b"}]},"localization":{"en":{"lb":"Read research report"}}}"""),
            [labHiddenJoin] = Node($$$"""
            {
              "notDisplayedQuest":true,
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"j1","conditionType":"Quest","target":"{{{labStepB}}}"},
                {"id":"j2","conditionType":"Quest","target":"{{{labStepA}}}"}
              ]}
            }
            """),
            [StorylineIds.TourChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TourChapter}}} name":"Tour"}},
             "conditions":{"AvailableForFinish":[{"target":"{{{tourTerminalRoad}}}"},{"target":"{{{skiesLoyalty}}}"}]}}
            """),
            [tourTerminalRoad] = Node("""
            {
              "location":"5704e554d2720bac5b8b456e",
              "conditions":{"AvailableForFinish":[
                {"id":"tr1","conditionType":"CounterCreator","value":1},
                {"id":"tr2","conditionType":"CounterCreator","value":1}
              ]},
              "localization":{"en":{"tr1":"Locate the entrance to the port Terminal","tr2":"Find a way to contact the soldiers at the Terminal"}}
            }
            """),
            [skiesLoyalty] = Node("""
            {
              "location":"5704e554d2720bac5b8b456e",
              "conditions":{"AvailableForFinish":[
                {"id":"sl1","conditionType":"TraderLoyalty","target":"54cb50c76803fa8b248b4571","value":2}
              ]},
              "localization":{"en":{"sl1":"Reach Loyalty Level 2 with Prapor"}}
            }
            """)
        }, Node($$$"""{"chapters":[{"ChapterId":"{{{labyrinthChapter}}}"},{"ChapterId":"{{{StorylineIds.TourChapter}}}"}]}"""), default, [], default, [], default, []);

        var maps = new MapLocaleResolver(CatalogFixtures.CreateNames(_table, null).Item1);
        var overrides = TaskMapOverrideCatalog.CreateForTests(new() { Version = 1 });
        var signals = SptLocationMapSignalCatalog.CreateForTests();
        var builder = new StoryIndexBuilder(_locale, new(_locale), _catalog, mapLocale: maps, mapAssigner: new(new(overrides, signals, maps), maps));
        var index = builder.Build(data);

        var lab = index.Chapters.Single(c => c.ChapterId == labyrinthChapter);
        Assert.Equal(2, lab.Steps.Count);
        Assert.DoesNotContain(lab.Steps, s => s.StepId == labHiddenJoin);
        Assert.True(lab.Steps.Single(s => s.StepId == labStepB).IsFinisher);

        var tour = index.Chapters.Single(c => c.ChapterId == StorylineIds.TourChapter);
        var road = tour.Steps.Single(s => s.StepId == tourTerminalRoad);
        Assert.All(road.Objectives, o => Assert.Equal("shoreline", o.Map?.Id));

        var loyalty = tour.Steps.Single(s => s.StepId == skiesLoyalty);
        Assert.Null(loyalty.Map);
        Assert.Null(Assert.Single(loyalty.Objectives).Map);
    }

    [Fact]
    public void QuestConditionPrefersTextMapOverLinkedLocationReordersPromotedFinisherAndCountsAdvisoryFailPoints()
    {
        static JsonElement Node(string json) => JsonSerializer.Deserialize<JsonElement>(json);
        const string tourQuestStep = "6800000000000000000000a1";
        const string linkedInterchangeQuest = "6800000000000000000000a2";
        const string linkedWoodsQuest = "6800000000000000000000a3";
        const string blueFireGvvStep = "6800000000000000000000b1";
        const string singleGvvStep = "6800000000000000000000b2";
        const string boreasJoinedFinisher = "69c267f6a27845a6970384fa";
        const string boreasHiddenJoin = "69d392247ad7670883046095";
        const string boreasAppendedBridge = "6a05e47ec8c57a62940cd74a";
        const string batyaTrustStep = "6800000000000000000000c1";
        const string skiesPraporStep = "68bdb25ad9e4342bb10c3449";

        var data = new StoryData(new()
        {
            [StorylineIds.TourChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TourChapter}}} name":"Tour"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{tourQuestStep}}}"},
               {"target":"{{{skiesPraporStep}}}"}
             ]}}
            """),
            [tourQuestStep] = Node($$$"""
            {
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"q_text_wins","conditionType":"Quest","target":"{{{linkedInterchangeQuest}}}","status":[4]},
                {"id":"q_loc_fallback","conditionType":"Quest","target":"{{{linkedWoodsQuest}}}","status":[4]}
              ]},
              "localization":{"en":{
                "q_text_wins":"Survive and extract from Customs or visit Customs 3 times",
                "q_loc_fallback":"Complete the linked outing"
              }}
            }
            """),
            [linkedInterchangeQuest] = Node("""{"location":"5714dbc024597771384a510d"}"""),
            [linkedWoodsQuest] = Node("""{"location":"5704e3c2d2720bac5b8b4567"}"""),
            [skiesPraporStep] = Node("""{"location":"any","traderId":"67f7af56c117b6140af2a607","conditions":{"AvailableForFinish":[{"id":"p1","conditionType":"GlobalVariableValue","target":"v_p","value":1}]},"localization":{"en":{"p1":"Wait for information from Prapor"}}}"""),
            [StorylineIds.BlueFireChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.BlueFireChapter}}} name":"Blue Fire"}},
             "conditions":{"AvailableForFinish":[{"target":"{{{blueFireGvvStep}}}"},{"target":"{{{singleGvvStep}}}"}]}}
            """),
            [blueFireGvvStep] = Node("""
            {
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"bf_lab","conditionType":"Quest","target":"69bbc4af341ea9456d09f65b","status":[4]},
                {"id":"bf_internal_gvv","conditionType":"GlobalVariableValue","target":"6900112a720f1388eef21d4c","value":1,"showCounter":false}
              ]},
              "localization":{"en":{"bf_lab":"Plant the hacking device in the server room in The Lab"}}
            }
            """),
            [singleGvvStep] = Node("""
            {
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"only_gvv","conditionType":"GlobalVariableValue","target":"v_only","value":1,"showCounter":false}
              ]}
            }
            """),
            [StorylineIds.BoreasChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.BoreasChapter}}} name":"Boreas"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{StorylineIds.BoreasHovercraftBoarding}}}"},
               {"target":"{{{boreasJoinedFinisher}}}"},
               {"target":"{{{boreasHiddenJoin}}}","isFinisher":true},
               {"target":"{{{boreasAppendedBridge}}}"}
             ]}}
            """),
            [StorylineIds.BoreasHovercraftBoarding] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"bh1","conditionType":"CounterCreator","value":1}]},"localization":{"en":{"bh1":"Board the hovercraft on Shoreline or Lighthouse"}}}"""),
            [boreasJoinedFinisher] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"bfin","conditionType":"GlobalVariableValue","target":"v_fin","value":1}]},"localization":{"en":{"bfin":"Ask the BTR driver how the scientist's rescue went"}}}"""),
            [boreasHiddenJoin] = Node($$$"""
            {
              "notDisplayedQuest":true,
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"bj1","conditionType":"Quest","target":"{{{boreasJoinedFinisher}}}"}]}
            }
            """),
            [boreasAppendedBridge] = Node("""
            {
              "location":"any",
              "conditions":{"AvailableForFinish":[{"id":"bbr","conditionType":"Quest","target":"69fe13048588099d740c1a7d","status":[4]}]},
              "localization":{"en":{"bbr":"Continue exploring the icebreaker"}}
            }
            """),
            [StorylineIds.LabyrinthChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.LabyrinthChapter}}} name":"The Labyrinth"}},
             "conditions":{"AvailableForFinish":[
               {"target":"{{{StorylineIds.LabyrinthKeycardsWait}}}"},
               {"target":"{{{StorylineIds.LabyrinthReport}}}"}
             ]}}
            """),
            [StorylineIds.LabyrinthKeycardsWait] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"lw1","conditionType":"GlobalVariableValue","target":"v_lw","value":1}]},"localization":{"en":{"lw1":"Wait for Jaeger to gather the keycards"}}}"""),
            [StorylineIds.LabyrinthReport] = Node("""{"location":"any","conditions":{"AvailableForFinish":[{"id":"lr1","conditionType":"CompletableItem","target":"rep"}]},"localization":{"en":{"lr1":"Locate and obtain the Labyrinth facility research report"}}}"""),
            [StorylineIds.BatyaChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.BatyaChapter}}} name":"Batya"}},
             "conditions":{"AvailableForFinish":[{"target":"{{{batyaTrustStep}}}"}]}}
            """),
            [batyaTrustStep] = Node($$$"""
            {
              "location":"any",
              "conditions":{
                "AvailableForFinish":[{"id":"bt1","conditionType":"CompletableItem","target":"note"}],
                "Fail":[
                  {"id":"f_batya_a","conditionType":"Quest","target":"{{{StorylineIds.BatyaTrustStateA}}}","status":[5]},
                  {"id":"f_batya_b","conditionType":"Quest","target":"{{{StorylineIds.BatyaTrustStateB}}}","status":[5]}
                ]
              },
              "localization":{"en":{"bt1":"Collect Batya report"}}
            }
            """),
            [StorylineIds.TicketChapter] = Node($$$"""
            {"localization":{"en":{"{{{StorylineIds.TicketChapter}}} name":"The Ticket"}},
             "conditions":{"AvailableForFinish":[{"target":"{{{StorylineIds.TerminalFinaleSavior}}}","isFinisher":true}]}}
            """),
            [StorylineIds.TerminalFinaleSavior] = Node("""{"location":"5704e554d2720bac5b8b456e","conditions":{"AvailableForFinish":[{"id":"ts1","conditionType":"CounterCreator","value":1}]},"localization":{"en":{"ts1":"Escape Terminal"}}}""")
        }, Node($$$"""
        {"chapters":[
          {"ChapterId":"{{{StorylineIds.TourChapter}}}"},
          {"ChapterId":"{{{StorylineIds.BlueFireChapter}}}"},
          {"ChapterId":"{{{StorylineIds.BoreasChapter}}}"},
          {"ChapterId":"{{{StorylineIds.LabyrinthChapter}}}"},
          {"ChapterId":"{{{StorylineIds.BatyaChapter}}}"},
          {"ChapterId":"{{{StorylineIds.TicketChapter}}}"}
        ]}
        """), default, [], default,
        [
            Node($$$"""{"id":"{{{StorylineIds.RusPostTape002Tpl}}}","subtitles":[]}"""),
            Node($$$"""{"id":"{{{StorylineIds.RusPostTape001Tpl}}}","subtitles":[]}"""),
            Node("""{"id":"688893c5a030f9346505e6d5","subtitles":[]}"""),
            Node("""{"id":"6811e9119b009e592c07a59e","subtitles":[]}""")
        ], default, []);

        var localeDict = new GlobalLocaleDictionary
        {
            [$"{StorylineIds.RusPostTape001Tpl} Name"] = "Rus Post audio tape 11.05 / 001",
            [$"{StorylineIds.RusPostTape002Tpl} Name"] = "Rus Post audio tape 11.05 / 002",
            ["688893c5a030f9346505e6d5 Name"] = "Cult victim audio tape #2",
            ["6811e9119b009e592c07a59e Name"] = "Cult victim audio tape #1",
        };
        var (locales, _) = CatalogFixtures.CreateNames(_table, localeDict);
        var storyLocale = new StoryLocalizationResolver(locales);
        var maps = new MapLocaleResolver(locales);
        var builder = new StoryIndexBuilder(storyLocale, new(storyLocale), _catalog, mapLocale: maps);
        var index = builder.Build(data);

        // 1. Quest condition text map beats linked task location; text without map falls back to linked location
        var tourStep = index.Chapters.Single(c => c.ChapterId == StorylineIds.TourChapter).Steps.Single(s => s.StepId == tourQuestStep);
        Assert.Equal("bigmap", tourStep.Objectives.Single(o => o.ConditionId == "q_text_wins").Map?.Id);
        Assert.Equal("woods", tourStep.Objectives.Single(o => o.ConditionId == "q_loc_fallback").Map?.Id);

        // 2. Falling Skies #7 Prapor override
        var praporStep = index.Chapters.Single(c => c.ChapterId == StorylineIds.TourChapter).Steps.Single(s => s.StepId == skiesPraporStep);
        Assert.Equal(NyxRaidCompanion.Core.Traders.TraderIdentityRegistry.Prapor, praporStep.TraderId);

        // 3. Blue Fire #5 keeps The Lab map and drops unlocalized internal GVV flag; single-objective GVV step is retained
        var bf = index.Chapters.Single(c => c.ChapterId == StorylineIds.BlueFireChapter);
        var bfStep = bf.Steps.Single(s => s.StepId == blueFireGvvStep);
        Assert.Equal("laboratory", bfStep.Map?.Id);
        Assert.Single(bfStep.Objectives);
        Assert.Equal("bf_lab", bfStep.Objectives[0].ConditionId);
        Assert.Single(bf.Steps.Single(s => s.StepId == singleGvvStep).Objectives);

        // 4. Boreas promoted finisher reorders after appended bridge; bridge resolves lowercase "the icebreaker"
        var boreas = index.Chapters.Single(c => c.ChapterId == StorylineIds.BoreasChapter);
        Assert.Equal([StorylineIds.BoreasHovercraftBoarding, boreasAppendedBridge, boreasJoinedFinisher], boreas.Steps.Select(s => s.StepId));
        Assert.True(boreas.Steps[^1].IsFinisher);
        Assert.Equal("icebreaker", boreas.Steps.Single(s => s.StepId == boreasAppendedBridge).Map?.Id);

        // 5. Advisory-only Critical hazard on Labyrinth increments FailPointCount to 1
        var labyrinth = index.Chapters.Single(c => c.ChapterId == StorylineIds.LabyrinthChapter);
        Assert.Equal(1, labyrinth.FailPointCount);

        // 6. Curated story map unlocks cover terminal, labyrinth, and icebreaker
        Assert.Contains(index.LocationUnlocks, u => u.MapId == "terminal" && u.ChapterId == StorylineIds.TicketChapter);
        Assert.Contains(index.LocationUnlocks, u => u.MapId == "labyrinth" && u.ChapterId == StorylineIds.LabyrinthChapter);
        Assert.Contains(index.LocationUnlocks, u => u.MapId == "icebreaker" && u.ChapterId == StorylineIds.BoreasChapter);

        // 7. Batya trust states classify as LightkeeperTrust without "the linked step"
        var batyaStep = index.Chapters.Single(c => c.ChapterId == StorylineIds.BatyaChapter).Steps.Single();
        var batyaTrigger = Assert.Single(batyaStep.FailTriggers);
        Assert.Equal("LightkeeperTrust", batyaTrigger.TriggerKind);
        Assert.DoesNotContain("the linked step", batyaTrigger.Summary, StringComparison.OrdinalIgnoreCase);

        // 8. Tapes bind Rus Post 001/002 to Blue Fire and sort naturally (001 < 002, #1 < #2)
        var rusPost = index.Tapes.Where(t => t.ChapterId == StorylineIds.BlueFireChapter).ToArray();
        Assert.Equal([StorylineIds.RusPostTape001Tpl, StorylineIds.RusPostTape002Tpl], rusPost.Select(t => t.TapeId));
        var cultTapes = index.Tapes.Where(t => t.Name.StartsWith("Cult victim", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["Cult victim audio tape #1", "Cult victim audio tape #2"], cultTapes.Select(t => t.Name));
    }

    [Fact]
    public void ProfileStoryStatusRollsUpVariableGroupsWithoutOverwritingDirectValues()
    {
        var index = new StoryIndexResponseDto(
            ApiVersion: "1.1.0",
            StoryIndexVersion: "v1",
            Locale: "en",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch,
            Chapters: [],
            Endings: [],
            EvidenceCatalog: new StoryEvidenceCatalogDto("maj", 8, "min", [], []),
            Tapes: [],
            DecisionForks: [],
            SideTaskImpacts: [],
            TraderUnlocks: [],
            LocationUnlocks: [],
            Advisories: []);
        var pmc = new PmcData
        {
            Variables = new Dictionary<MongoId, int>
            {
                [new MongoId("660000000000000000000001")] = 2,
                [new MongoId("660000000000000000000002")] = 3,
                [new MongoId("660000000000000000000099")] = 99,
            }
        };
        var groups = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["6600000000000000000000aa"] = ["660000000000000000000001", "660000000000000000000002"],
            ["660000000000000000000099"] = ["660000000000000000000001"],
        };

        var status = ProfileStoryStatusSnapshotProvider.Build(index, new(("profile-1", pmc)), groups);
        Assert.Equal(5, status.Variables["6600000000000000000000aa"]);
        Assert.Equal(99, status.Variables["660000000000000000000099"]);
    }

    [Fact]
    public void MenuTraderDialogueStepsDropRaidMapWhileInRaidTradersKeepMap()
    {
        static JsonElement Node(string json) => JsonDocument.Parse(json).RootElement.Clone();
        const string mechanicId = "5a7c2eca46aef81a7ca2145d";
        const string lightkeeperId = "638f541a29ffd1183d187f57";
        var data = new StoryData(new Dictionary<string, JsonElement>
        {
            ["ch"] = Node("""{"conditions":{"AvailableForFinish":[{"target":"talk_mech"},{"target":"talk_lk"}]}}"""),
            ["talk_mech"] = Node($$$"""
            {
              "traderId":"{{{mechanicId}}}",
              "location":"any",
              "conditions":{"AvailableForFinish":[
                {"id":"c0","conditionType":"GlobalVariableValue","target":"v1","value":1},
                {"id":"c1","conditionType":"Quest","parentId":"c0","target":"linked_customs","status":[4]}
              ]},
              "localization":{"en":{
                "talk_mech name":"Talk to Mechanic about the EMP blast",
                "c0":"Talk to Mechanic about the EMP blast",
                "c1":"Gain access to Mechanic"
              }}
            }
            """),
            ["linked_customs"] = Node("""{"location":"56f40101d2720b2a4d8b45d6"}"""),
            ["talk_lk"] = Node($$$"""
            {
              "traderId":"{{{lightkeeperId}}}",
              "location":"5704e4dad2720bb55b8b4567",
              "conditions":{"AvailableForFinish":[{"id":"c2","conditionType":"CounterCreator","counter":{"conditions":[{"conditionType":"Location","target":["Lighthouse"]}]}}]},
              "localization":{"en":{"talk_lk name":"Talk to Lightkeeper","c2":"Talk to Lightkeeper"}}
            }
            """),
        }, Node("""{"chapters":[{"ChapterId":"ch"}]}"""), default, [], default, [], default, []);

        var index = new StoryIndexBuilder(_locale, new(_locale), _catalog).Build(data);
        var chapter = Assert.Single(index.Chapters);
        var mechStep = chapter.Steps.Single(s => s.StepId == "talk_mech");
        var lkStep = chapter.Steps.Single(s => s.StepId == "talk_lk");

        // Menu trader talk step & its "Gain access to Mechanic" child drop inherited Customs map
        Assert.Null(mechStep.Map);
        Assert.All(mechStep.Objectives, o => Assert.Null(o.Map));

        // In-raid Lightkeeper talk step preserves Lighthouse map
        Assert.Equal("lighthouse", lkStep.Map?.Id);
    }
}
