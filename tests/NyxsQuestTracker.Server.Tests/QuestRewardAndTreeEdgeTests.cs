using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Tests.TestSupport;
using NyxsQuestTracker.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestRewardAndTreeEdgeTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string AmmoItemTpl = "54527ac44bdc2d36668b4567";

    [Theory]
    [InlineData(new[] { 5 }, "OnFail")]
    [InlineData(new[] { 2 }, "OnAccept")]
    [InlineData(new[] { 3 }, "OnAccept")]
    [InlineData(new[] { 2, 4 }, "OnAcceptOrComplete")]
    [InlineData(new[] { 2, 4, 5 }, "OnAcceptOrComplete")]
    [InlineData(new[] { 4, 5 }, "OnCompleteOrFail")]
    [InlineData(new[] { 4 }, "OnComplete")]
    [InlineData(new int[0], "Unknown")]
    public void InferTriggerMapsStatusSetsCorrectly(int[] statuses, string expectedTrigger)
    {
        Assert.Equal(expectedTrigger, QuestIndexTreeBuilder.InferTrigger(statuses));
    }

    [Fact]
    public void BuildTreeFromIndexPopulatesPrerequisiteTriggerAndAvailableAfterSeconds()
    {
        var treeBuilder = CreateTreeBuilder();

        var prereqQuest = CreateIndexQuest("q-prev", links: [], startRequirements: []);
        var nextQuest = CreateIndexQuest(
            "q-next",
            links: [new QuestLinkDto("Prerequisite", "q-prev", [2, 4])],
            startRequirements:
            [
                new QuestStartRequirementDto(
                    Kind: "Quest",
                    QuestId: "q-prev",
                    Statuses: [2, 4],
                    AvailableAfterSecondsMin: 75600,
                    AvailableAfterSecondsMax: 75600)
            ]);
        var immediateQuest = CreateIndexQuest(
            "q-immediate",
            links: [new QuestLinkDto("Prerequisite", "q-prev", [4])],
            startRequirements:
            [
                new QuestStartRequirementDto(
                    Kind: "Quest",
                    QuestId: "q-prev",
                    Statuses: [4],
                    AvailableAfterSecondsMin: 0,
                    AvailableAfterSecondsMax: 0)
            ]);

        var index = new QuestIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: "v1",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new QuestIndexStatsDto(3, 0, 0),
            Quests: [prereqQuest, nextQuest, immediateQuest]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var quests = tree.Traders.SelectMany(t => t.Quests).ToDictionary(q => q.QuestId);

        var edgeDelayed = Assert.Single(quests["q-next"].UnlockedBy);
        Assert.Equal("OnAcceptOrComplete", edgeDelayed.Trigger);
        Assert.Equal(75600, edgeDelayed.AvailableAfterSeconds);

        var edgeImmediate = Assert.Single(quests["q-immediate"].UnlockedBy);
        Assert.Equal("OnComplete", edgeImmediate.Trigger);
        Assert.Null(edgeImmediate.AvailableAfterSeconds);

        var serialized = JsonSerializer.Serialize(edgeImmediate);
        Assert.DoesNotContain("availableAfterSeconds", serialized, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildTreeFromIndexForwardsTrimmedExitNameOntoQuestConditionNodeDto()
    {
        var treeBuilder = CreateTreeBuilder();
        var exitQuest = CreateIndexQuest("q-exit", links: [], startRequirements: []) with
        {
            Objectives =
            [
                new QuestIndexObjectiveDto(
                    RootConditionId: "root-1",
                    RootConditionType: "CounterCreator",
                    Leaves:
                    [
                        new QuestIndexObjectiveLeafDto(
                            ObjectiveId: "q-exit:c1",
                            ConditionId: "c1",
                            ConditionGuid: null,
                            MissingConditionGuid: false,
                            ConditionType: "ExitName",
                            Depth: 1,
                            Path: "root[0].c1",
                            ExitName: "  V-Ex_light  ",
                            ConditionIndex: 0),
                        new QuestIndexObjectiveLeafDto(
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

        var index = new QuestIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: "v1",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new QuestIndexStatsDto(1, 1, 2),
            Quests: [exitQuest]);

        var tree = treeBuilder.BuildTreeFromIndex(index, 1);
        var builtQuest = Assert.Single(tree.Traders.SelectMany(static t => t.Quests));
        Assert.Equal(2, builtQuest.Objectives.Count);

        Assert.Equal("V-Ex_light", builtQuest.Objectives[0].ExitName);
        Assert.Null(builtQuest.Objectives[1].ExitName);

        var withExitJson = JsonSerializer.Serialize(builtQuest.Objectives[0]);
        Assert.Contains("\"exitName\":\"V-Ex_light\"", withExitJson, StringComparison.Ordinal);

        var withoutExitJson = JsonSerializer.Serialize(builtQuest.Objectives[1]);
        Assert.DoesNotContain("exitName", withoutExitJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StartedUnlockRewardsAreExtractedWithOnAcceptSuffixAndDeduplicatedAgainstDerivedUnlocks()
    {
        var extractor = CreateRewardExtractor();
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

        var startedItems = extractor.ExtractQuestStartedItemRewards(doc.RootElement);
        Assert.Single(startedItems);
        Assert.Equal("Item", startedItems[0].Type);
        Assert.Null(startedItems[0].Stage);

        var startedUnlocks = extractor.ExtractQuestStartedUnlockRewards(doc.RootElement, PraporId);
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
            new QuestRewardDto("AssortmentUnlock", assortUnlock.Label, null)
        };
        var merged = extractor.MergeRewards(Array.Empty<QuestRewardDto>(), startedUnlocks, duplicateDerived);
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

        var (eventPrereqs, serializedRoots) = QuestIndexBuilder.SerializeAndScanStartConditions(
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

        var scanner = new QuestConditionTreeScanner(owner: null!);
        var prereqs = scanner.ExtractPrerequisites(
            "q-single-pass",
            serializedRoots,
            [startCond],
            [],
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(1, serializeCount);
        var link = Assert.Single(prereqs.Links);
        Assert.Equal("q-prev", link.TargetQuestId);
        Assert.Equal(3600, prereqs.AcceptDelaySecondsMin);
        var req = Assert.Single(prereqs.StartRequirements);
        Assert.Equal("Quest", req.Kind);
        Assert.Equal(3600, req.AvailableAfterSecondsMin);
    }

    private static (SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNameResolver) CreateDisplayResolvers()
    {
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();
        var localeTable = new LocaleTable
        {
            Global = [],
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" }
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                localeServiceLogger,
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                }));
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Nickname = "Prapor" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] }
        };
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var questLocale = new QuestLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            questLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback),
            new LocaleDiagnosticsService(localeCatalog, questLocale));

        return (localeCatalog, displayNameResolver);
    }

    private static QuestIndexRewardExtractor CreateRewardExtractor()
    {
        var (localeCatalog, displayNameResolver) = CreateDisplayResolvers();
        return new QuestIndexRewardExtractor(
            displayNameResolver,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNameResolver));
    }

    private static QuestIndexTreeBuilder CreateTreeBuilder()
    {
        var traders = new TradersTable();
        var templateTable = CreateEmptyTemplateTable();
        var assortUnlocks = new TraderQuestAssortUnlockIndex(traders, templateTable, static _ => "Trader", static id => id, static id => id);
        var serviceUnlocks = new TraderQuestServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Trader", static (s, _) => s);
        var hideout = new HideoutTable
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
            Settings = null!,
            Qte = []
        };
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        var (localeCatalog, displayNameResolver) = CreateDisplayResolvers();
        var prodUnlocks = new HideoutQuestProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])),
            new HideoutLocaleResolver(localeCatalog),
            displayNameResolver);

        return new QuestIndexTreeBuilder(
            CreateRewardExtractor(),
            assortUnlocks,
            serviceUnlocks,
            prodUnlocks);
    }

    private static TemplateTable CreateEmptyTemplateTable()
        => new()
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
        };

    private static QuestIndexQuestDto CreateIndexQuest(
        string questId,
        IReadOnlyList<QuestLinkDto> links,
        IReadOnlyList<QuestStartRequirementDto> startRequirements)
        => new(
            QuestId: questId,
            QuestName: questId,
            NameLocaleKey: null,
            Name: questId,
            TraderId: PraporId,
            TraderName: "Prapor",
            DbLocation: "any",
            DisplayLocation: new QuestDisplayLocationDto("AnyLocation"),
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
}
