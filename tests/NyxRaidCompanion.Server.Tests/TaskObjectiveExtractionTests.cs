using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskObjectiveExtractionTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";

    [Fact]
    public void TreeBuilderRestrictsTargetTaskIdToQuestConditionsAndExtractsKillTargets()
    {
        var treeBuilder = CreateTreeBuilder(out _, out _, out _);

        var task = new TaskIndexTaskDto(
            TaskId: "q-combat",
            TaskName: "q-combat",
            NameLocaleKey: null,
            Name: "Combat Audit",
            TraderId: PraporId,
            TraderName: "Prapor",
            DbLocation: "any",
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
            ObjectiveRootCount: 1,
            ObjectiveLeafCount: 5,
            Objectives:
            [
                new TaskIndexObjectiveDto(
                    RootConditionId: "root-1",
                    RootConditionType: "CounterCreator",
                    Leaves:
                    [
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-sell",
                            ConditionId: "c-sell",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "SellItemToTrader",
                            Depth: 1,
                            Path: "root.c-sell",
                            Target: "544fb45d4bdc2dee738b4568,5755356824597772cb798962",
                            ConditionIndex: 0),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-quest",
                            ConditionId: "c-quest",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Quest",
                            Depth: 1,
                            Path: "root.c-quest",
                            Target: "  5936da9e86f7742d65037edf  ",
                            ConditionIndex: 1),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-boss",
                            ConditionId: "c-boss",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Kills",
                            Depth: 1,
                            Path: "root.c-boss",
                            Target: "Savage",
                            BotRoles: [" bossBully ", "BOSSBULLY", "followerBully", "   "],
                            ConditionIndex: 2),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-pmc",
                            ConditionId: "c-pmc",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Shots",
                            Depth: 1,
                            Path: "root.c-pmc",
                            Target: " Usec ",
                            BotRoles: [],
                            ConditionIndex: 3),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-combat:c-any",
                            ConditionId: "c-any",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Kills",
                            Depth: 1,
                            Path: "root.c-any",
                            Target: "Any",
                            BotRoles: null,
                            ConditionIndex: 4),
                    ]),
            ],
            FailObjectives: [],
            FailRules: []);

        var index = new TaskIndexResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: "v-tree-audit",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskIndexStatsDto(1, 1, 5),
            Tasks: [task]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var builtTask = Assert.Single(tree.Traders.SelectMany(static t => t.Tasks));
        var nodes = builtTask.Objectives.ToDictionary(static n => n.ConditionId);

        // SellItemToTrader does NOT leak target template list into TargetTaskId.
        Assert.Null(nodes["c-sell"].TargetTaskId);
        Assert.Null(nodes["c-sell"].KillTargets);

        // Quest condition preserves TargetTaskId.
        Assert.Equal("5936da9e86f7742d65037edf", nodes["c-quest"].TargetTaskId);
        Assert.Null(nodes["c-quest"].KillTargets);

        // Kills/Shots populate KillTargets (preferring BotRoles over generic Target, ignoring "Any").
        Assert.Null(nodes["c-boss"].TargetTaskId);
        Assert.Equal(["bossBully", "followerBully"], nodes["c-boss"].KillTargets);

        Assert.Equal(["Usec"], nodes["c-pmc"].KillTargets);
        Assert.Null(nodes["c-any"].KillTargets);
        Assert.DoesNotContain("killTargets", JsonSerializer.Serialize(nodes["c-any"]), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ObjectiveExtractorPopulatesFailObjectiveItemLabels()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-fail-labels-");
        try
        {
            var (_, localeCatalog, displayNames) = CreateTreeBuilderWithItemLocale(
                SalewaTpl,
                "Salewa first aid kit");
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var rewardExtractor = new TaskIndexRewardExtractor(
                displayNames,
                traderLocale,
                hideoutLocale,
                new SkillDisplayNameResolver(displayNames));
            var taskConfig = CreateEmptyQuestConfig();
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);
            var builder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "task-visibility.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: new SptTaskConfigProvider(taskConfig),
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, taskConfig, tempDir.FullName),
                mapLocale: mapLocale,
                traderLocale: traderLocale,
                taskAssortUnlockIndex: null!,
                taskServiceUnlockIndex: null!,
                hideoutLocale: hideoutLocale,
                taskProductionUnlockIndex: null!,
                taskSourceReader: null!,
                rewardExtractor: rewardExtractor,
                logger: logger,
                displayNameResolver: displayNames);

            using var failConditionDoc = JsonDocument.Parse($$"""
                {
                  "id": "fail-item-1",
                  "conditionType": "HandoverItem",
                  "target": ["{{SalewaTpl}}"],
                  "value": 1
                }
                """);

            var extractor = new TaskObjectiveExtractor(builder);
            var definition = new TaskDefinitionBuildModel(
                Task: null!,
                TaskId: "q-fail-item",
                InternalTaskName: "q-fail-item",
                NameLocaleKey: "q-fail-item name",
                DisplayTaskName: "Fail Item Test",
                TraderId: PraporId,
                DbLocation: "any",
                RequiredSide: "any",
                MinLevel: 1,
                StartConditions: [],
                FinishConditions: [],
                FailConditions: [failConditionDoc.RootElement.Clone()]);

            var extracted = extractor.Extract(
                definition,
                new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase),
                new MapResolutionCounters(),
                new TaskIndexBuilder.BuildDiagnostics());

            var failLeaf = Assert.Single(Assert.Single(extracted.FailObjectives).Leaves);
            var failReq = Assert.Single(failLeaf.RequiredItems!);
            Assert.Equal(["Salewa first aid kit"], failReq.TargetItemLabels);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static TaskIndexTreeBuilder CreateTreeBuilder(
        out SptLocaleCatalog localeCatalog,
        out SptDisplayNameResolver displayNames,
        out TemplateTable templateTable)
    {
        var (builder, loc, disp) = CreateTreeBuilderWithItemLocale(SalewaTpl, "Salewa");
        localeCatalog = loc;
        displayNames = disp;
        templateTable = CreateEmptyTemplateTable();
        return builder;
    }
}
