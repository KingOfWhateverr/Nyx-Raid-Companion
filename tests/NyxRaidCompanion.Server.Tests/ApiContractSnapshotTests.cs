using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;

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
        using var services = TaskIndexProgressEndpointTests.CreateProgressServices(temp, logger, out _);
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

        var payload = new
        {
            meta,
            versions = await Request("versions", RaidBoardProgressEndpoints.HandleVersionsAsync),
            index = await Request("index", RaidBoardIndexEndpoints.HandleIndexTreeAsync),
            status = await Request("status", RaidBoardProgressEndpoints.HandleStatusAsync),
            items = await Request("items", RaidBoardProgressEndpoints.HandleItemsAsync),
            hideout = await Request("hideout", RaidBoardProgressEndpoints.HandleHideoutAsync),
            skills = await Request("skills", RaidBoardProgressEndpoints.HandleSkillsAsync),
            achievements = await Request("achievements", RaidBoardProgressEndpoints.HandleAchievementsAsync),
            storyIndex,
            storyStatus,
            taskVisibilityGet = await Request(visibility, RaidBoardSettingsEndpoints.HandleTaskVisibilityGetAsync),
            taskVisibilityPost = await PostVisibility(),
            rebuildStates = CaptureStates(provider)
        };

        var actual = JsonSerializer.Serialize(payload, RaidBoardEndpointUtilities.JsonOptions).ReplaceLineEndings("\n") + "\n";
        var path = Path.GetFullPath("../../../../Fixtures/api-contract.snapshot.json", AppContext.BaseDirectory);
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
        var task = Assert.Single(index.Tasks) with { Objectives = objectives, ObjectiveRootCount = 2, ObjectiveLeafCount = 2 };
        var seeded = index with { IndexVersion = "contract", Tasks = [task], Stats = new(1, 2, 2) };
        provider._runtimeState.StoreSuccessfulBuild(seeded, seeded.IndexVersion, signature);
        provider.GetOrBuildTree(profile);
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
                conditions = new
                {
                    AvailableForFinish = new[] { new { id = "listen", conditionType = "CompletableItem", target = "tape" } },
                    Fail = new[] { new { conditionType = "Quest", target = StorylineIds.MakeAmends, status = new List<int> { 4 } } }
                }
            })
        };
        var data = new StoryData(tasks,
            Node(new { chapters = new[] { new { ChapterId = chapter } } }),
            JsonSerializer.Deserialize<JsonElement>("""
                {"elements":[{"Trader":"Kerman","Lines":[
                  {"Id":"accept","ConfirmationKey":"Warning_Sky_05_accept"},
                  {"Id":"refuse","ConfirmationKey":"Warning_Sky_05_refuse"},
                  {"Actions":[{"type":"SetVariable","saveScope":"Profile","variableId":"v"}],"Trigger":{"Conditions":[{"completableItemId":"tape"}]}}
                ]}]}
                """),
            [Node(new { id = StorylineIds.MajorEvidence, variables = new List<string> { "v" } })], default,
            [Node(new { id = "tape" })],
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
