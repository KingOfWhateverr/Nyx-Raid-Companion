using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Core.Traders;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

[Collection("MetadataCache")]
public sealed class ApiContractSnapshotTests
{
    private const string ProfileId = TaskIndexProgressEndpointTests.ProfileAId;
    private const string Start = "2026-01-01T00:00:00.0000000Z";
    private const string End = "2026-01-01T00:00:01.0000000Z";

    [Fact]
    public async Task WireContractMatchesSharedSnapshot()
    {
        using var temp = new TempTestDirectory();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        using var services = TaskIndexProgressEndpointTests.CreateProgressServices(
            temp,
            logger,
            out _,
            configureServices: sc => ConfigureContractExtensions(sc, temp));
        var provider = services.GetRequiredService<TaskIndexProvider>();
        var selected = new SelectedPmcProfileResult(services.GetRequiredService<SelectedPmcProfileResolver>().Resolve(ProfileId));
        SeedHandovers(provider, selected);

        async Task<JsonNode> Request(string path, Func<HttpContext, ISptLogger<NyxRaidCompanionMod>, Task> handler, string? body = null)
        {
            var context = CreateHttpContext(services, body == null ? "GET" : "POST", "/raidboard/api/" + path, $"?profileId={ProfileId}", body);
            await handler(context, logger);
            Assert.Equal(200, context.Response.StatusCode);
            var response = JsonNode.Parse(ReadResponseBody(context))!;
            if (path is "status" or "items" or "hideout" or "skills" or "achievements")
            {
                FreezeTimestamp(response, "generatedAtUtc");
            }

            return response;
        }

        var meta = await Request("meta", RaidBoardUiEndpoints.WriteMetaAsync);
        Assert.False(string.IsNullOrWhiteSpace(meta["modVersion"]?.GetValue<string>()));
        meta["modVersion"] = "0.0.0-contract";
        Assert.True(meta["serverTimeUtcMs"]!.GetValue<long>() > 0);
        meta["serverTimeUtcMs"] = 1767225601000L;
        FreezeTimestamp(meta["indexState"]!, "completedUtc");
        var storyIndex = BuildStory();
        var pmc = new PmcData
        {
            Quests = [new() { StartTime = 0, StatusTimers = [], QId = new(StorylineIds.GiveCaseToPrapor), Status = QuestStatusEnum.Started }]
        };
        var storyStatus = ProfileStoryStatusSnapshotProvider.Build(storyIndex, new((ProfileId, pmc)));
        var hazard = Assert.Single(storyStatus.ActiveHazards);
        Assert.Null(hazard.ChapterId);
        Assert.Equal("General", hazard.ChapterName);

        const string visibility = "settings/task-visibility";
        async Task<JsonNode> PostVisibility()
        {
            // Keep the POST from starting background work against the test database.
            provider._runtimeState.MarkBuildStarted();
            return await Request(visibility, RaidBoardSettingsEndpoints.HandleTaskVisibilityPostAsync, """{"showArenaTasks":false}""");
        }

        const string pins = "settings/pins";
        var pinsPost = await Request(
            pins,
            RaidBoardSettingsEndpoints.HandlePinsPostAsync,
            $$"""{"profileId":"{{ProfileId}}","pinnedTaskIds":["q-level"],"pinnedAchievementIds":["660000000000000000000ac1"],"pinnedEndingId":"{{StorylineIds.Savior}}"}""");
        var pinsGet = await Request(pins, RaidBoardSettingsEndpoints.HandlePinsGetAsync);

        var index = await Request("index", RaidBoardIndexEndpoints.HandleIndexTreeAsync);
        Assert.True(index["buildDurationMs"]!.GetValue<long>() >= 0);
        index["buildDurationMs"] = 1L;

        var payload = new
        {
            meta,
            versions = await Request("versions", RaidBoardProgressEndpoints.HandleVersionsAsync),
            index,
            status = await Request("status", RaidBoardProgressEndpoints.HandleStatusAsync),
            items = await Request("items", RaidBoardProgressEndpoints.HandleItemsAsync),
            hideout = await Request("hideout", RaidBoardProgressEndpoints.HandleHideoutAsync),
            skills = await Request("skills", RaidBoardProgressEndpoints.HandleSkillsAsync),
            achievements = await Request("achievements", RaidBoardProgressEndpoints.HandleAchievementsAsync),
            storyIndex,
            storyStatus,
            pinsGet,
            pinsPost,
            taskVisibilityGet = await Request(visibility, RaidBoardSettingsEndpoints.HandleTaskVisibilityGetAsync),
            taskVisibilityPost = await PostVisibility(),
            rebuildStates = CaptureStates(provider)
        };

        var actual = JsonSerializer.Serialize(payload, RaidBoardEndpointUtilities.JsonOptions).ReplaceLineEndings("\n") + "\n";
        var path = IOPath.GetFullPath("../../../../fixtures/api-contract.snapshot.json", AppContext.BaseDirectory);
        if (string.Equals(Environment.GetEnvironmentVariable("NYX_UPDATE_CONTRACT_SNAPSHOT"), "1", StringComparison.Ordinal))
        {
            File.WriteAllText(path, actual);
        }
        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
    }

    private static void FreezeTimestamp(JsonNode response, string key)
    {
        Assert.True(DateTime.TryParseExact(response[key]!.GetValue<string>(), "O",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var timestamp));
        Assert.Equal(DateTimeKind.Utc, timestamp.Kind);
        response[key] = End;
    }

    private static TaskIndexProvider.IndexBuildStateSnapshot[] CaptureStates(TaskIndexProvider provider)
    {
        var state = new TaskIndexRuntimeState();
        var source = new TaskIndexProvider(state, provider._buildPipeline, provider._warmupService);
        var initial = source.GetIndexBuildStateSnapshot();
        state.MarkBuildStarted();
        var building = source.GetIndexBuildStateSnapshot() with { StartedUtc = Start };
        state.MarkReady();
        var ready = source.GetIndexBuildStateSnapshot() with { StartedUtc = Start, CompletedUtc = End };
        state.MarkBuildStarted();
        state.MarkFailed("Build failed");
        var failed = source.GetIndexBuildStateSnapshot() with { StartedUtc = Start, CompletedUtc = End };
        TaskIndexProvider.IndexBuildStateSnapshot[] states = [initial, building, ready, failed];
        Assert.Equal(Enum.GetNames<TaskIndexRuntimeState.BuildState>(), states.Select(snapshot => snapshot.State));
        return states;
    }

    private static void SeedHandovers(TaskIndexProvider provider, SelectedPmcProfileResult profile)
    {
        var signature = provider._buildPipeline.GetFilterSignature(profile);
        Assert.True(provider._runtimeState.TryGetCachedIndex(signature, out var index));
        var objectives = ConditionFlattener.BuildObjectives(
        [
            JsonSerializer.Deserialize<JsonElement>("""{"id":"single","conditionType":"HandoverItem","target":["544fb45d4bdc2dee738b4568"],"value":1}"""),
            JsonSerializer.Deserialize<JsonElement>("""{"id":"choice","conditionType":"HandoverItem","target":["544fb45d4bdc2dee738b4568","544fb25a4bdc2dfb738b4567"],"value":2}""")
        ], new Dictionary<string, int>());
        var task = Assert.Single(index.Tasks) with
        {
            Objectives = objectives,
            ObjectiveRootCount = 2,
            ObjectiveLeafCount = 2,
            QuestPool = new TaskQuestPoolDto("pool-prapor-ll2", TraderIdentityRegistry.Prapor, 2, 1, 8, IsMember: true),
        };
        var seeded = index with { IndexVersion = "contract", Tasks = [task], Stats = new(1, 2, 2) };
        provider._runtimeState.StoreSuccessfulBuild(seeded, seeded.IndexVersion, signature);
        provider.GetOrBuildTree(profile);
    }

    private static void ConfigureContractExtensions(IServiceCollection services, TempTestDirectory tempDir)
    {
        var jsonUtil = CreateJsonUtil();
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ex_customs_pmc_auto"] = "Dorms V-Ex",
            ["ex_customs_coop_boiler"] = "Boiler Room Basement (Co-op)",
            ["ex_customs_scav_admin"] = "Administration Gate",
            ["tr_customs_factory"] = "Transit to Factory",
            ["5449016a4bdc2d6f028b456f Name"] = "Roubles",
            ["660000000000000000000ac1 name"] = "Contract Witness",
            ["660000000000000000000ac1 description"] = "Survive the golden contract test.",
        });

        var vex = (Exit)RuntimeHelpers.GetUninitializedObject(typeof(Exit));
        vex.Name = "ex_customs_pmc_auto";
        vex.PassageRequirement = RequirementState.TransferItem;
        vex.Id = "5449016a4bdc2d6f028b456f";
        vex.Count = 5000;
        vex.EligibleForPMC = true;

        var coop = (Exit)RuntimeHelpers.GetUninitializedObject(typeof(Exit));
        coop.Name = "ex_customs_coop_boiler";
        coop.PassageRequirement = RequirementState.ScavCooperation;
        coop.EligibleForPMC = true;

        var transit = (Transit)RuntimeHelpers.GetUninitializedObject(typeof(Transit));
        transit.Id = 1;
        transit.IsActive = true;
        transit.Name = "tr_customs_factory";
        transit.Target = "factory4_day";
        transit.Location = "factory4_day";

        var bigmapBase = (LocationBase)RuntimeHelpers.GetUninitializedObject(typeof(LocationBase));
        bigmapBase.Id = "bigmap";
        bigmapBase.Exits = [vex, coop];
        bigmapBase.Transits = [transit];

        var scavAdmin = jsonUtil.Deserialize<AllExtractsExit>("""{"Name":"ex_customs_scav_admin","Side":"Scav","PassageRequirement":"None","ExfiltrationTime":10,"Id":""}""")!;
        var bigmapLocation = new Location
        {
            Base = bigmapBase,
            AllExtracts = [scavAdmin],
        };
        var locationTable = new LocationTable
        {
            Bigmap = bigmapLocation,
            Develop = new Location(),
            Factory4Day = new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = new Location(),
            Lighthouse2 = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = new Location(),
            SandboxHigh = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            FactoryEvent = new Location(),
            Base = new LocationsBase { Paths = [] },
        };
        services.AddSingleton(new SptMapExfilCatalog(locationTable, localeCatalog, displayNames));

        var templates = CreateEmptyTemplateTable();
        templates.Achievements!.Add(
            jsonUtil.Deserialize<Achievement>("""
                {
                  "id": "660000000000000000000ac1",
                  "imageUrl": "",
                  "assetPath": "",
                  "rewards": [],
                  "conditions": { "availableForFinish": [], "fail": [] },
                  "instantComplete": false,
                  "showNotificationsInGame": true,
                  "showProgress": true,
                  "prefab": "",
                  "rarity": "Rare",
                  "hidden": false,
                  "showConditions": true,
                  "progressBarEnabled": false,
                  "side": "Pmc",
                  "index": 1
                }
                """)!);
        services.RemoveAll<ProfileAchievementProgressSnapshotProvider>();
        services.AddSingleton(sp =>
        {
            var mapLocale = sp.GetRequiredService<MapLocaleResolver>();
            var traderLocale = sp.GetRequiredService<TraderLocaleResolver>();
            var rewardExtractor = new TaskIndexRewardExtractor(
                displayNames,
                traderLocale,
                new HideoutLocaleResolver(localeCatalog),
                new Skills.SkillDisplayNameResolver(displayNames));
            var achCatalog = new SptAchievementCatalog(templates, jsonUtil, displayNames, rewardExtractor, mapLocale);
            return new ProfileAchievementProgressSnapshotProvider(
                sp.GetRequiredService<SelectedPmcProfileResolver>(),
                achCatalog,
                new AchievementIconResolver(achCatalog, new ImageRouterService(), new FileUtil(), tempDir.FullName),
                displayNames,
                new RaidBoardSnapshotCache());
        });
    }

    private static StoryIndexResponseDto BuildStory()
    {
        static JsonElement Node(object value) => JsonSerializer.SerializeToElement(value);
        const string step = StorylineIds.GiveCaseToPrapor;
        const string chapter = StorylineIds.BatyaChapter;
        var tasks = new Dictionary<string, JsonElement>
        {
            [chapter] = Node(new { conditions = new { AvailableForFinish = new[] { new { target = step } } } }),
            [StorylineIds.MakeAmends] = Node(new { }),
            [step] = Node(new
            {
                location = "56f40101d2720b2a4d8b45d6",
                conditions = new
                {
                    AvailableForFinish = new[] { new { id = "listen", conditionType = "CompletableItem", target = "tape" } },
                    Fail = new[] { new { conditionType = "Quest", target = StorylineIds.MakeAmends, status = new List<int> { 4 } } }
                },
                rewards = new
                {
                    Success = new object[]
                    {
                        new { type = "TraderUnlock", target = TraderIdentityRegistry.Prapor },
                        new { type = "LocationUnlock", target = "56f40101d2720b2a4d8b45d6" }
                    }
                }
            })
        };
        var data = new StoryData(tasks,
            Node(new { chapters = new[] { new { ChapterId = chapter } } }),
            JsonSerializer.Deserialize<JsonElement>("""
                {"elements":[{"Trader":"Kerman","Lines":[
                  {"Id":"accept","ConfirmationKey":"Warning_Sky_05_accept"},
                  {"Id":"refuse","ConfirmationKey":"Warning_Sky_05_refuse"},
                  {"Actions":[{"type":"SetVariable","saveScope":"Profile","variableId":"v"}],"Trigger":{"Conditions":[{"completableItemId":"tape"}]}},
                  {"Actions":[{"type":"SetVariable","saveScope":"Profile","variableId":"v_minor"}],"Trigger":{"Conditions":[{"completableItemId":"note_minor"}]}}
                ]}]}
                """),
            [
                Node(new { id = StorylineIds.MajorEvidence, variables = new List<string> { "v" } }),
                Node(new { id = StorylineIds.MinorEvidence, variables = new List<string> { "v_minor" } })
            ],
            default,
            [Node(new { id = "tape", subtitles = new[] { new { id = "sub1", start = 0.0, end = 2.5 } } })],
            Node(new { elements = new[] { new { id = StorylineIds.Savior, systemName = "rescue", conditions = new[] { new { target = step } } } } }), []);
        var locale = new StoryLocalizationResolver();
        var catalog = new StoryAdvisoriesCatalog();
        Assert.NotEmpty(catalog.Entries);
        var index = new StoryIndexBuilder(locale, new(locale), catalog).Build(data);
        Assert.Equal(step, Assert.Single(index.DecisionForks).StepId);
        Assert.Equal(step, Assert.Single(index.SideTaskImpacts).AffectedStepId);
        return index with
        {
            GeneratedAtUtc = DateTimeOffset.UnixEpoch,
            StoryIndexVersion = "story",
            Advisories = [new("case", null, [step], null, "Warning", "TapeOrder", "Tape order", "Listen first.")]
        };
    }
}
