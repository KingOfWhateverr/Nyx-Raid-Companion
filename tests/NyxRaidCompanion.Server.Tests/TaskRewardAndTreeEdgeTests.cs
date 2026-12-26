using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.RewardFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskRewardAndTreeEdgeTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string AmmoItemTpl = "54527ac44bdc2d36668b4567";

    [Theory]
    [InlineData(new[] { 5 }, "OnFail")]
    [InlineData(new[] { 2 }, "OnAccept")]
    [InlineData(new[] { 3 }, "OnAccept")]
    [InlineData(new[] { 2, 4 }, "OnAcceptOrComplete")]
    [InlineData(new[] { 3, 4 }, "OnAcceptOrComplete")]
    [InlineData(new[] { 2, 4, 5 }, "OnAcceptCompleteOrFail")]
    [InlineData(new[] { 3, 4, 5 }, "OnAcceptCompleteOrFail")]
    [InlineData(new[] { 4, 5 }, "OnCompleteOrFail")]
    [InlineData(new[] { 4 }, "OnComplete")]
    [InlineData(new int[0], "Unknown")]
    public void InferTriggerMapsStatusSetsCorrectly(int[] statuses, string expectedTrigger)
    {
        Assert.Equal(expectedTrigger, TaskIndexTreeBuilder.InferTrigger(statuses));
    }

    [Fact]
    public void BuildTreeFromIndexPopulatesPrerequisiteTriggerAndAvailableAfterSeconds()
    {
        var treeBuilder = CreateTreeBuilder();

        var prereqTask = CreateIndexTask("q-prev", links: [], startRequirements: []);
        var nextTask = CreateIndexTask(
            "q-next",
            links: [new TaskLinkDto("Prerequisite", "q-prev", [2, 4])],
            startRequirements:
            [
                new TaskStartRequirementDto(
                    Kind: "Task",
                    TaskId: "q-prev",
                    Statuses: [2, 4],
                    AvailableAfterSecondsMin: 75600,
                    AvailableAfterSecondsMax: 75600)
            ]);
        var immediateTask = CreateIndexTask(
            "q-immediate",
            links: [new TaskLinkDto("Prerequisite", "q-prev", [4])],
            startRequirements:
            [
                new TaskStartRequirementDto(
                    Kind: "Task",
                    TaskId: "q-prev",
                    Statuses: [4],
                    AvailableAfterSecondsMin: 0,
                    AvailableAfterSecondsMax: 0)
            ]);

        var rangedTask = CreateIndexTask(
            "q-ranged",
            links: [new TaskLinkDto("Prerequisite", "q-prev", [2, 4, 5])],
            startRequirements:
            [
                new TaskStartRequirementDto(
                    Kind: "Task",
                    TaskId: "q-prev",
                    Statuses: [2, 4, 5],
                    AvailableAfterSecondsMin: 21600,
                    AvailableAfterSecondsMax: 39600)
            ]);

        var index = new TaskIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "v1",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskIndexStatsDto(4, 0, 0),
            Tasks: [prereqTask, nextTask, immediateTask, rangedTask]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var tasks = tree.Traders.SelectMany(t => t.Tasks).ToDictionary(q => q.TaskId);

        var edgeDelayed = Assert.Single(tasks["q-next"].UnlockedBy);
        Assert.Equal("OnAcceptOrComplete", edgeDelayed.Trigger);
        Assert.Equal(75600, edgeDelayed.AvailableAfterSeconds);
        Assert.Null(edgeDelayed.AvailableAfterSecondsMax);

        var edgeRanged = Assert.Single(tasks["q-ranged"].UnlockedBy);
        Assert.Equal("OnAcceptCompleteOrFail", edgeRanged.Trigger);
        Assert.Equal(21600, edgeRanged.AvailableAfterSeconds);
        Assert.Equal(39600, edgeRanged.AvailableAfterSecondsMax);

        var edgeImmediate = Assert.Single(tasks["q-immediate"].UnlockedBy);
        Assert.Equal("OnComplete", edgeImmediate.Trigger);
        Assert.Null(edgeImmediate.AvailableAfterSeconds);
        Assert.Null(edgeImmediate.AvailableAfterSecondsMax);

        var serialized = JsonSerializer.Serialize(edgeImmediate);
        Assert.DoesNotContain("availableAfterSeconds", serialized, StringComparison.OrdinalIgnoreCase);

        var serializedDelayed = JsonSerializer.Serialize(edgeDelayed);
        Assert.DoesNotContain("availableAfterSecondsMax", serializedDelayed, StringComparison.OrdinalIgnoreCase);

        var serializedRanged = JsonSerializer.Serialize(edgeRanged);
        Assert.Contains("\"availableAfterSecondsMax\":39600", serializedRanged, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildTreeFromIndexForwardsTrimmedExitNameOntoTaskConditionNodeDto()
    {
        var treeBuilder = CreateTreeBuilder();
        var exitTask = CreateIndexTask("q-exit", links: [], startRequirements: []) with
        {
            Objectives =
            [
                new TaskIndexObjectiveDto(
                    RootConditionId: "root-1",
                    RootConditionType: "CounterCreator",
                    Leaves:
                    [
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-exit:c1",
                            ConditionId: "c1",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "ExitName",
                            Depth: 1,
                            Path: "root[0].c1",
                            ExitName: "  V-Ex_light  ",
                            ConditionIndex: 0),
                        new TaskIndexObjectiveLeafDto(
                            ObjectiveId: "q-exit:c2",
                            ConditionId: "c2",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "Location",
                            Depth: 1,
                            Path: "root[0].c2",
                            ExitName: "   ",
                            ConditionIndex: 1),
                    ]),
            ],
        };

        var index = new TaskIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "v1",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskIndexStatsDto(1, 1, 2),
            Tasks: [exitTask]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var builtTask = Assert.Single(tree.Traders.SelectMany(static t => t.Tasks));
        Assert.Equal(2, builtTask.Objectives.Count);

        Assert.Equal("V-Ex_light", builtTask.Objectives[0].ExitName);
        Assert.Null(builtTask.Objectives[1].ExitName);

        var withExitJson = JsonSerializer.Serialize(builtTask.Objectives[0]);
        Assert.Contains("\"exitName\":\"V-Ex_light\"", withExitJson, StringComparison.Ordinal);

        var withoutExitJson = JsonSerializer.Serialize(builtTask.Objectives[1]);
        Assert.DoesNotContain("exitName", withoutExitJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StartedUnlockRewardsAreExtractedWithOnAcceptSuffixAndDeduplicatedAgainstDerivedUnlocks()
    {
        var extractor = CreateDefaultRewardExtractor();
        using var doc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Started": [
                  {
                    "type": "Item",
                    "value": 1,
                    "items": [ { "_id": "i1", "_tpl": "{{AmmoItemTpl}}" } ]
                  },
                  {
                    "type": "AssortmentUnlock",
                    "traderId": "{{PraporId}}",
                    "loyaltyLevel": 2,
                    "items": [ { "_id": "i2", "_tpl": "{{AmmoItemTpl}}" } ]
                  },
                  {
                    "type": "ProductionScheme",
                    "traderId": "10",
                    "loyaltyLevel": 1,
                    "items": [ { "_id": "i3", "_tpl": "{{AmmoItemTpl}}" } ]
                  }
                ],
                "Success": []
              }
            }
            """);

        var startedItems = extractor.ExtractTaskStartedItemRewards(doc.RootElement);
        Assert.Single(startedItems);
        Assert.Equal("Item", startedItems[0].Type);
        Assert.Null(startedItems[0].Stage);

        var startedUnlocks = extractor.ExtractTaskStartedUnlockRewards(doc.RootElement, PraporId);
        Assert.Equal(2, startedUnlocks.Count);

        var assortUnlock = Assert.Single(startedUnlocks, r => r.Type == "AssortmentUnlock");
        Assert.Equal("Started", assortUnlock.Stage);
        Assert.Equal($"Unlock purchase of {AmmoItemTpl} at Prapor LL2", assortUnlock.Label);
        Assert.DoesNotContain(" (On Accept)", assortUnlock.Label, StringComparison.OrdinalIgnoreCase);

        var productionUnlock = Assert.Single(startedUnlocks, r => r.Type == "ProductionScheme");
        Assert.Equal("Started", productionUnlock.Stage);
        Assert.Equal($"Unlock craft for {AmmoItemTpl} at Area 10 level 1", productionUnlock.Label);
        Assert.DoesNotContain(" (On Accept)", productionUnlock.Label, StringComparison.OrdinalIgnoreCase);

        var duplicateDerived = new[]
        {
            new TaskRewardDto("AssortmentUnlock", assortUnlock.Label, null)
        };
        var merged = extractor.MergeRewards(Array.Empty<TaskRewardDto>(), startedUnlocks, duplicateDerived);
        Assert.Equal(2, merged.Count);
        Assert.Equal(assortUnlock.Label, merged[0].Label);
        Assert.Equal("Started", merged[0].Stage);
    }

    [Fact]
    public void SerializeAndScanStartConditionsReusesPreserializedRootsWithoutExtraSerialization()
    {
        var serializeCount = 0;
        object startCond = new { };
        var warnings = new List<string>();

        var (eventPrereqs, serializedRoots) = TaskIndexBuilder.SerializeAndScanStartConditions(
            "q-single-pass",
            [startCond],
            _ =>
            {
                serializeCount++;
                using var doc = JsonDocument.Parse(
                    """{"conditionType":"Quest","target":"q-prev","status":[4],"availableAfter":3600}""");
                return doc.RootElement.Clone();
            },
            warnings);

        Assert.Empty(warnings);
        Assert.Equal(1, serializeCount);
        Assert.Equal(["q-prev"], eventPrereqs);
        Assert.NotNull(serializedRoots);

        var scanner = new TaskConditionTreeScanner(owner: null!);
        var prereqs = scanner.ExtractPrerequisites(
            "q-single-pass",
            serializedRoots,
            [startCond],
            [],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(1, serializeCount);
        var link = Assert.Single(prereqs.Links);
        Assert.Equal("q-prev", link.TargetTaskId);
        Assert.Equal(3600, prereqs.AcceptDelaySecondsMin);
        var req = Assert.Single(prereqs.StartRequirements);
        Assert.Equal("Task", req.Kind);
        Assert.Equal(3600, req.AvailableAfterSecondsMin);
    }

    [Fact]
    public void ExclusionStatusesRemainVisibleAndDoNotCreatePrerequisiteEdges()
    {
        using var doc = JsonDocument.Parse("""{"conditionType":"Quest","target":"q-conflict","status":[0,"AvailableForStart"]}""");
        var (eventPrerequisites, roots) = TaskIndexBuilder.SerializeAndScanStartConditions("q", [new object()], _ => doc.RootElement, []);
        Assert.Empty(eventPrerequisites);
        var scanner = new TaskConditionTreeScanner(owner: null!);
        var projected = scanner.ExtractPrerequisites("q", roots, [], [], new Dictionary<string, int>());

        var exclusion = Assert.Single(projected.Links);
        Assert.Equal(TaskExclusion.Kind, exclusion.Kind);
        Assert.Equal([0, 1], exclusion.TargetStatuses);
        Assert.Equal(TaskExclusion.Kind, Assert.Single(projected.StartRequirements).Kind);
    }

    [Fact]
    public void AssortmentStagesRemainDistinctWhenRewardsAreMergedAgain()
    {
        var extractor = CreateDefaultRewardExtractor();
        var assortId = new MongoId("aaaaaaaaaaaaaaaaaaaaaaaa");
        var taskId = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb");
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId) },
                Dialogue = [],
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
                {
                    ["started"] = new() { [assortId] = taskId },
                    ["success"] = new() { [assortId] = taskId },
                    ["fail"] = new() { [assortId] = taskId },
                },
                Assort = new TraderAssort { Items = [new Item { Id = assortId, Template = new MongoId(AmmoItemTpl) }] },
            },
        };
        var alternative = new MongoId("cccccccccccccccccccccccc");
        var retired = new MongoId("dddddddddddddddddddddddd");
        var config = new SptTaskConfigProvider(new QuestConfig
        {
            WithheldQuests = [taskId],
            RetiredQuests = [retired],
            HiddenVariableGates = new() { [taskId] = new HiddenVariableGate { Level = 25 } },
            SharedAssortUnlocks = new() { [taskId] = [alternative], [alternative] = [taskId] },
            QuestLocationUnlocks = new() { [taskId] = "Icebreaker" },
            MailRedeemTimeHours = [],
            UsecOnlyQuests = [],
            BearOnlyQuests = [],
            ProfileBlacklist = [],
            ProfileWhitelist = [],
            RepeatableQuestTemplates = null!,
            ShowNonSeasonalEventQuests = false,
            EventQuests = [],
            RepeatableQuests = [],
            LocationIdMap = []
        });
        var snapshot = config.GetOrLoad();
        Assert.Contains(taskId.ToString(), snapshot.WithheldTaskIds);
        Assert.Contains(retired.ToString(), snapshot.RetiredTaskIds);
        Assert.False(TaskDefinitionProjector.IsSideTask(false, false, "54cb50c76803fa8b248b4571", "Mall Cop", snapshot.RetiredTaskIds.Contains(retired.ToString())));
        Assert.Equal(25, snapshot.HiddenVariableGates[taskId.ToString()].Level);
        Assert.Equal("Icebreaker", snapshot.QuestLocationUnlocks[taskId.ToString()]);
        var unlocks = new TraderTaskAssortUnlockIndex(traders, CreateEmptyTemplateTable(), static _ => "Prapor",
            static id => id, static id => id, config: config);
        var rewards = unlocks.GetRewardsForTask(taskId.ToString());
        Assert.Equal(rewards, unlocks.GetRewardsForTask(alternative.ToString()));
        var merged = extractor.MergeRewards(rewards, rewards);
        Assert.Equal(["fail", "started", "success"], merged.Select(static reward => reward.Stage).Order(StringComparer.Ordinal));
    }

    private static (SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNameResolver) CreateDisplayResolvers()
    {
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Nickname = "Prapor" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] }
        };
        return CreateLocalizationStack(traders);
    }

    [Fact]
    public void SideTasksExcludeStoryWithheldAndHiddenPlaceholders()
    {
        Assert.False(TaskDefinitionProjector.IsSideTask(true, false, PraporId, "Named", false));
        Assert.False(TaskDefinitionProjector.IsSideTask(false, false, PraporId, "Named", true));
        Assert.False(TaskDefinitionProjector.IsSideTask(false, true, PraporId, " ", false));
        Assert.False(TaskDefinitionProjector.IsSideTask(false, true, "688246518448b05efd61d461", "Named", false));
        Assert.True(TaskDefinitionProjector.IsSideTask(false, true, PraporId, "Named", false));
    }

    [Fact]
    public void HiddenAndExplicitStartRequirementsKeepValuesAndAlternatives()
    {
        var rule = new HiddenVariableGate
        {
            Level = 25,
            Trader = new MongoId(PraporId),
            Standing = 1,
            AnyOf = [new HiddenVariableGate { Level = 40 }, new HiddenVariableGate { Target = new MongoId(AmmoItemTpl) }]
        };
        var requirements = TaskConditionTreeScanner.HiddenRequirements(rule, "bear", id => id, _ => "Prapor").ToList();
        Assert.Equal(25, requirements[0].Value);
        Assert.Equal(PraporId, requirements[1].TraderId);
        Assert.Contains(" or ", requirements[2].Label);
        Assert.DoesNotContain(AmmoItemTpl, requirements[2].Label);
        using var doc = JsonDocument.Parse("""
            [{"conditionType":"PrestigeLevel","compareMethod":">=","value":2},
             {"conditionType":"HasItem","target":["item"],"value":3}]
            """);
        TaskIndexBuilder.ScanForStartRequirements(doc.RootElement, requirements.Add);
        Assert.Equal(new TaskStartRequirementDto("PrestigeLevel", ">=", 2), requirements[3]);
        Assert.Equal(new TaskStartRequirementDto("HasItem", Value: 3, TargetId: "item"), requirements[4]);
    }

    [Fact]
    public void UnlockRewardsNameTheMapAndTraderAndOmitInternalVariables()
    {
        using var doc = JsonDocument.Parse("""
            {"rewards":{"Success":[
                {"type":"LocationUnlock","target":"69af492a4819ea4ba10a69c5"},
                {"type":"GlobalVariable","target":"internal"},
                {"type":"TraderDialogueUnlock","target":"54cb50c76803fa8b248b4571"}]}}
            """);
        var rewards = CreateDefaultRewardExtractor().ExtractTaskSuccessRewards(doc.RootElement, PraporId);
        Assert.Equal(["LocationUnlock", "TraderDialogueUnlock"], rewards.Select(r => r.Type));
        Assert.Contains("Icebreaker", rewards[0].Label);
        Assert.Contains("Prapor", rewards[1].Label);
    }

    private static TaskIndexRewardExtractor CreateDefaultRewardExtractor()
    {
        var (localeCatalog, displayNameResolver) = CreateDisplayResolvers();
        return new TaskIndexRewardExtractor(
            displayNameResolver,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNameResolver));
    }

    private static TaskIndexTreeBuilder CreateTreeBuilder()
    {
        var traders = new TradersTable();
        var templateTable = CreateEmptyTemplateTable();
        var assortUnlocks = new TraderTaskAssortUnlockIndex(traders, templateTable, static _ => "Trader", static id => id, static id => id);
        var serviceUnlocks = new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Trader", static (s, _) => s);
        var hideout = CreateHideoutTable();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var (localeCatalog, displayNameResolver) = CreateDisplayResolvers();
        var prodUnlocks = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, CreateJsonUtil()),
            new HideoutLocaleResolver(localeCatalog),
            displayNameResolver);

        return new TaskIndexTreeBuilder(
            CreateDefaultRewardExtractor(),
            assortUnlocks,
            serviceUnlocks,
            prodUnlocks);
    }

    private static TaskIndexTaskDto CreateIndexTask(
        string taskId,
        IReadOnlyList<TaskLinkDto> links,
        IReadOnlyList<TaskStartRequirementDto> startRequirements)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            NameLocaleKey: null,
            Name: taskId,
            TraderId: PraporId,
            TraderName: "Prapor",
            DbLocation: "any",
            DisplayLocation: new TaskDisplayLocationDto("AnyLocation"),
            MinLevel: 1,
            StartRequirements: startRequirements,
            RequiredSide: "any",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            Links: links,
            Status: 0,
            ObjectiveRootCount: 0,
            ObjectiveLeafCount: 0,
            Objectives: [],
            FailObjectives: [],
            FailRules: []);
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string ItemTplA = "54527ac44bdc2d36668b4567";
    private const string CustomizationId = "64ef3fa81a5f313cb144bf89";

    [Fact]
    public void TraderUnlockRewardHandlerPopulatesTargetTraderId()
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(CreateTradersTable());
        var extractor = CreateRewardExtractor(displayNames, localeCatalog);

        using var doc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  { "type": "TraderUnlock", "target": "{{TherapistId}}" },
                  { "type": "TraderUnlock", "traderId": "{{PraporId}}" },
                  { "type": "TraderUnlock" }
                ]
              }
            }
            """);

        var rewards = extractor.ExtractTaskSuccessRewards(doc.RootElement, PraporId);

        Assert.Equal(3, rewards.Count);
        Assert.Equal("TraderUnlock", rewards[0].Type);
        Assert.Equal(TherapistId, rewards[0].TargetTraderId);
        Assert.Contains("Therapist", rewards[0].Label, StringComparison.Ordinal);

        Assert.Equal("TraderUnlock", rewards[1].Type);
        Assert.Equal(PraporId, rewards[1].TargetTraderId);
        Assert.Contains("Prapor", rewards[1].Label, StringComparison.Ordinal);

        Assert.Equal("TraderUnlock", rewards[2].Type);
        Assert.Equal(PraporId, rewards[2].TargetTraderId);
    }

    [Fact]
    public void ExtendedRewardsPreserveTargetsStackCountAndRaidFlag()
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(
            CreateTradersTable(),
            new Dictionary<string, Dictionary<string, string>>
            {
                ["en"] = new() { [$"{CustomizationId} Name"] = "Predator", [$"{ItemTplA} name"] = "The Next Task" },
            });
        var extractor = CreateRewardExtractor(displayNames, localeCatalog);
        using var doc = JsonDocument.Parse($$"""
            [
                {"type":"Stub"},
                {"type":"CustomizationOffer","target":"{{CustomizationId}}"},
                {"type":"StashRows","value":2},
                {"type":"TraderStandingReset","target":"{{PraporId}}","value":0.15},
                {"type":"Quest","target":"{{ItemTplA}}"},
                {"type":"Item","value":4,"findInRaid":true,"items":[{"_tpl":"{{ItemTplA}}","upd":{"StackObjectsCount":1} }]}
            ]
            """);

        var rewards = extractor.ExtractRewardArray(doc.RootElement);
        Assert.Equal(5, rewards.Count);
        Assert.Contains("Predator", Assert.Single(rewards, static reward => reward.Type == "CustomizationOffer").Label, StringComparison.Ordinal);
        Assert.Equal(2, Assert.Single(rewards, static reward => reward.Type == "StashRows").Amount);
        var reset = Assert.Single(rewards, static reward => reward.Type == "TraderStandingReset");
        Assert.Equal(PraporId, reset.TargetTraderId);
        Assert.Equal(0.15, reset.StandingValue);
        Assert.Equal(ItemTplA, Assert.Single(rewards, static reward => reward.Type == "Task").TargetTaskId);
        var item = Assert.Single(rewards, static reward => reward.Type == "Item");
        Assert.Equal(4, item.Amount);
        Assert.True(item.FindInRaid);
    }

    [Fact]
    public void ExtractRewardArrayHandlesAssortmentUnlockCustomizationDirectAndItemRewards()
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(
            CreateTradersTable(),
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{ItemTplA} Name"] = "M855A1",
                    [$"{CustomizationId} Name"] = "USEC Predator",
                },
            });
        var extractor = CreateRewardExtractor(displayNames, localeCatalog);

        using var doc = JsonDocument.Parse($$"""
            [
              {
                "type": "AssortmentUnlock",
                "traderId": "{{PraporId}}",
                "loyaltyLevel": 3,
                "items": [ { "_id": "r1", "_tpl": "{{ItemTplA}}" } ]
              },
              {
                "type": "CustomizationDirect",
                "target": "{{CustomizationId}}"
              },
              {
                "type": "Item",
                "items": [ { "_id": "r2", "_tpl": "{{ItemTplA}}", "upd": { "StackObjectsCount": 30 } } ]
              }
            ]
            """);

        var rewards = extractor.ExtractRewardArray(doc.RootElement);

        Assert.Equal(3, rewards.Count);

        Assert.Equal("AssortmentUnlock", rewards[0].Type);
        Assert.Equal(ItemTplA, rewards[0].SourceItemTpl);
        Assert.Contains("M855A1", rewards[0].Label, StringComparison.Ordinal);
        Assert.Contains("Prapor", rewards[0].Label, StringComparison.Ordinal);

        Assert.Equal("CustomizationDirect", rewards[1].Type);
        Assert.Contains("USEC Predator", rewards[1].Label, StringComparison.Ordinal);

        Assert.Equal("Item", rewards[2].Type);
        Assert.Equal(ItemTplA, rewards[2].SourceItemTpl);
        Assert.Equal(30, rewards[2].Amount);
        Assert.Equal("M855A1", rewards[2].Label);

        using var nonArray = JsonDocument.Parse("{}");
        Assert.Empty(extractor.ExtractRewardArray(nonArray.RootElement));
    }

    [Fact]
    public void ExtractRewardArrayPopulatesSourceItemTplForAchievementRewards()
    {
        const string achievementId = "65141c24ec10ff011f17ccac";
        var (localeCatalog, displayNames) = CreateLocalizationStack(
            CreateTradersTable(),
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{achievementId} name"] = "All-Wheel Drive",
                },
            });
        var extractor = CreateRewardExtractor(displayNames, localeCatalog);

        using var doc = JsonDocument.Parse($$"""
            [
              {
                "type": "Achievement",
                "target": "{{achievementId}}"
              }
            ]
            """);

        var reward = Assert.Single(extractor.ExtractRewardArray(doc.RootElement));
        Assert.Equal("Achievement", reward.Type);
        Assert.Equal(achievementId, reward.SourceItemTpl);
        Assert.Contains("All-Wheel Drive", reward.Label, StringComparison.Ordinal);
    }
}
