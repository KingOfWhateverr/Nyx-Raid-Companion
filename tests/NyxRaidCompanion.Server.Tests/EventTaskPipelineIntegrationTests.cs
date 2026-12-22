using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EventTaskPipelineIntegrationTests
{
    private static readonly TaskEventMetadataDto EventMetadata = new(
        IsOfferGate: false,
        GateTaskIds: ["event-gate"],
        Categories: ["general"]);

    [Fact]
    public void PreparedGraphUsesOnlyDistinctPrerequisiteLinks()
    {
        var prepared = new TaskPreparedDefinitionBuildModel(
            CreateDefinition("event-descendant"),
            ["event-gate", "EVENT-GATE"]);

        var node = Assert.Single(TaskIndexBuilder.BuildEventTaskGraphNodes([prepared]));

        Assert.Equal("event-descendant", node.TaskId);
        Assert.Equal(["event-gate"], node.PrerequisiteTaskIds, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiddenMalformedTaskCannotFailTheTolerantEventGraphPass()
    {
        var warnings = new List<string>();
        var serializationAttempt = 0;
        var prerequisites = TaskIndexBuilder.ExtractEventPrerequisiteTaskIds(
            "hidden-usec-task",
            [null, new object(), new object()],
            _ =>
            {
                serializationAttempt++;
                if (serializationAttempt == 1)
                {
                    throw new InvalidOperationException("malformed mod condition");
                }

                using var document = JsonDocument.Parse(
                    """{"conditionType":"Quest","target":"event-gate","status":[4]}""");
                return document.RootElement.Clone();
            },
            warnings);

        Assert.Equal(["event-gate"], prerequisites);
        Assert.Equal(2, warnings.Count);
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            requiredSide: "usec",
            profileSide: "bear",
            eventMetadata: null,
            new TaskVisibilityStore.TaskVisibilitySettingsDto(
                schemaVersion: 1,
                christmasMode: EventVisibilityModes.Show,
                halloweenMode: EventVisibilityModes.Show,
                mortarStrikesMode: EventVisibilityModes.Show,
                otherEventsMode: EventVisibilityModes.Show,
                showArenaTasks: true)));
    }

    [Fact]
    public void EventMetadataChangesIndexContentHash()
    {
        var stats = new TaskIndexStatsDto(1, 0, 0);
        var ordinary = CreateIndexTask(eventMetadata: null);
        var eventTask = CreateIndexTask(EventMetadata);

        var ordinaryHash = TaskIndexBuilder.ComputeContentHash(RaidBoardVersions.ApiVersion, stats, [ordinary]);
        var eventHash = TaskIndexBuilder.ComputeContentHash(RaidBoardVersions.ApiVersion, stats, [eventTask]);

        Assert.NotEqual(ordinaryHash, eventHash);
    }

    [Fact]
    public void TreeProjectionPreservesEventMetadata()
    {
        var source = CreateIndexTask(EventMetadata);
        var index = new TaskIndexResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: "event-index",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(1, 0, 0),
            Tasks: [source]);

        var tree = CreateTreeBuilder().BuildTreeFromIndex(index, buildDurationMs: 0);
        var branch = Assert.Single(Assert.Single(tree.Traders).Tasks);

        Assert.Equal(RaidBoardVersions.ApiVersion, tree.ApiVersion);
        Assert.Equal(EventMetadata, branch.Event);
    }

    private static TaskDefinitionBuildModel CreateDefinition(string taskId)
        => new(
            Task: null!,
            TaskId: taskId,
            InternalTaskName: taskId,
            NameLocaleKey: taskId,
            DisplayTaskName: taskId,
            TraderId: "trader",
            DbLocation: null,
            RequiredSide: "any",
            MinLevel: 1,
            StartConditions: [],
            FinishConditions: [],
            FailConditions: []);

    internal static TaskIndexTaskDto CreateIndexTask(TaskEventMetadataDto? eventMetadata)
        => new(
            TaskId: "event-descendant",
            TaskName: "event-descendant",
            NameLocaleKey: "event-descendant name",
            Name: "Event descendant",
            TraderId: "trader",
            TraderName: "Trader",
            DbLocation: null,
            DisplayLocation: new TaskDisplayLocationDto("AnyLocation"),
            MinLevel: 1,
            StartRequirements: [],
            RequiredSide: "any",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            Links: [],
            Status: 0,
            ObjectiveRootCount: 0,
            ObjectiveLeafCount: 0,
            Objectives: [],
            FailObjectives: [],
            FailRules: [],
            Event: eventMetadata);

    internal static TaskIndexTreeBuilder CreateTreeBuilder(Story.StoryIndexProvider? story = null)
    {
        var traders = new TradersTable();
        var assortUnlocks = new TraderTaskAssortUnlockIndex(
            traders,
            new TemplateTable
            {
                Character = [],
                CustomisationStorage = [],
                Items = [],
                Prestige = null!,
                Quests = [],
                RepeatableQuests = null!,
                Handbook = null!,
                Customization = [],
                Dialogue = null!,
                Profiles = [],
                Prices = [],
                DefaultEquipmentPresets = [],
                Achievements = [],
                CustomAchievements = [],
                LocationServices = null!,
                MainQuestNotes = [],
                MainQuests = null!,
                QuestChains = null!,
                VariableGroups = [],
                QuestVariables = [],
                SubtitleTracks = [],
                Tapes = [],
                Endings = null!,
                LeagueRanks = []
            },
            static _ => "Trader",
            static id => id,
            static id => id);
        var serviceUnlocks = new TraderTaskServiceUnlockIndex(
            new TraderServiceCatalog(traders),
            static _ => "Trader",
            static (service, _) => service);

        var hideout = new HideoutTable
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
            Settings = null!,
            Qte = []
        };
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var productionUnlocks = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])),
            null!,
            null!);

        return new TaskIndexTreeBuilder(
            new TaskIndexRewardExtractor(null!, null!, null!, null!),
            assortUnlocks,
            serviceUnlocks,
            productionUnlocks, story: story);
    }
}
