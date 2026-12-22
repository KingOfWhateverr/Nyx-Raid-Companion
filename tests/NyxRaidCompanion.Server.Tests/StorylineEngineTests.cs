using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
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
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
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

    [Fact]
    public void LocalDatabaseContract()
    {
        var root = Environment.GetEnvironmentVariable("NYX_STORY_DATABASE");
        if (string.IsNullOrEmpty(root)) return;
        foreach (var key in new[] { "Quests", "MainQuests", "MainQuestNotes", "Dialogue", "VariableGroups", "QuestVariables", "Tapes", "Endings" })
        {
            var field = typeof(TemplateTable).GetProperty(key)!;
            field.SetValue(_table, _json.Deserialize(File.ReadAllText(Path.Combine(root, "templates", char.ToLowerInvariant(key[0]) + key[1..] + ".json")), field.PropertyType));
        }
        var english = _json.Deserialize<GlobalLocaleDictionary>(File.ReadAllText(Path.Combine(root, "locales", "global", "en.json")));
        var (locales, names) = Bc3FeaturesTests.CreateNames(_table, english);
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
        var maps = new MapLocaleResolver(Bc3FeaturesTests.CreateNames(_table, null).Item1);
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
    public void SkillCatalogReadsListTargets()
    {
        const string id = "68d82af444abe9f4e6f8fbaf";
        var task = TaskSkillRequirementCatalogTests.CreateTask(id, new SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition
        {
            Id = new("111111111111111111111111"),
            DynamicLocale = false,
            ConditionType = "Skill",
            Target = new(["", "Strength"], null!),
            Value = 5d
        });
        var templates = CreateEmptyTemplateTable();
        templates.Quests[new(id)] = task;
        Assert.Equal("Strength", Assert.Single(new TaskSkillRequirementCatalog(templates, _json).LoadAll()).SkillId);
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
        var resolver = new SelectedPmcProfileResolver(new ProfileSelectionService(() => profiles, new ActiveProfileTracker(null!), new SelectedProfileStore(logger, temp.FilePath("profile.json"))));
        var index = Provider();
        var provider = new ProfileStoryStatusSnapshotProvider(index, new());
        using var services = new ServiceCollection().AddSingleton(index).AddSingleton(provider).AddSingleton(resolver).BuildServiceProvider();
        async Task<JsonElement> Call(bool status, string known = "")
        {
            var context = CreateGetContext(services, $"?profileId={id}&knownStoryStatusVersion={known}");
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
}
