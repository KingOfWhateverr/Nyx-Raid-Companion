using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EditionProductionUnlockTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";

    [Fact]
    public void EditionTokenNormalizerNormalizesUnheardAndTaskIndexBuilderSuppressesEditionRejectedProductionSchemeReinjection()
    {
        // (part 1): EditionTokenNormalizer normalizes "Unheard", "The Unheard Edition", hyphens, and spaces consistently.
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("Unheard"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("The Unheard Edition"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("unheard-edition"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("  THE   UNHEARD-EDITION  "));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("unheard_edition"));
        Assert.Equal("edge_of_darkness", EditionTokenNormalizer.Normalize("Edge of Darkness"));
        Assert.Equal("edge_of_darkness", EditionTokenNormalizer.Normalize("edge-of-darkness"));
        Assert.Equal("prepare_for_escape", EditionTokenNormalizer.Normalize("Prepare for Escape"));
        Assert.Equal(string.Empty, EditionTokenNormalizer.Normalize("   "));

        // (part 2): Thirsty - Secrets: TaskIndexBuilder & TaskIndexTreeBuilder suppress HideoutTaskProductionUnlockIndex
        // re-injection when the task's own ProductionScheme reward for that product TPL was rejected by edition filtering.
        var tempDir = Directory.CreateTempSubdirectory("nrc-thirsty-");
        try
        {
            const string thirstySecretsId = "67449e4d37857f429c080a4b";
            const string secretCraftProductTpl = "67449b6c89d5e126030331b5";

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [$"{thirstySecretsId} name"] = "Thirsty - Secrets",
                [$"{secretCraftProductTpl} Name"] = "Secret Hydration Pack",
                ["hideout_area_10_name"] = "Workbench",
                [$"{PraporId} Nickname"] = "Prapor",
            });

            var templates = CreateEmptyTemplateTable();
            var questJson = $$"""
                {
                  "_id": "{{thirstySecretsId}}",
                  "QuestName": "Thirsty - Secrets",
                  "name": "{{thirstySecretsId}} name",
                  "traderId": "{{PraporId}}",
                  "location": "any",
                  "type": "Completion",
                  "restartable": false,
                  "note": "",
                  "isKey": false,
                  "status": 0,
                  "changeQuestMessageText": "",
                  "progressSource": "",
                  "rankingModes": [],
                  "gameModes": [],
                  "arenaLocations": [],
                  "instantComplete": false,
                  "secretQuest": false,
                  "canShowNotificationsInGame": true,
                  "description": "",
                  "failMessageText": "",
                  "startedMessageText": "",
                  "successMessageText": "",
                  "acceptPlayerMessage": "",
                  "declinePlayerMessage": "",
                  "completePlayerMessage": "",
                  "image": "",
                  "side": "Pmc",
                  "conditions": {
                    "AvailableForStart": [],
                    "AvailableForFinish": [
                      {
                        "id": "67449e4d37857f429c080a4c",
                        "index": 0,
                        "dynamicLocale": false,
                        "conditionType": "HandoverItem",
                        "target": ["{{SalewaTpl}}"],
                        "value": 1
                      }
                    ],
                    "Fail": []
                  },
                  "rewards": {
                    "Started": [],
                    "Success": [
                      {
                        "id": "67449e4d37857f429c080a4d",
                        "type": "ProductionScheme",
                        "traderId": 10,
                        "loyaltyLevel": 2,
                        "unavailableInGameEditions": ["The Unheard Edition"],
                        "items": [
                          {
                            "_id": "67449e4d37857f429c080a4e",
                            "_tpl": "{{secretCraftProductTpl}}"
                          }
                        ]
                      }
                    ],
                    "Fail": []
                  }
                }
                """;
            templates.Quests[new MongoId(thirstySecretsId)] = jsonUtil.Deserialize<SptQuest>(questJson)!;

            // Hideout recipe references QuestComplete on thirstySecretsId WITHOUT a recipe-level GameVersion restriction.
            var hideout = CreateHideoutTable();
            hideout.Production!.Recipes!.Add(CreateRecipe(
                id: "770000000000000000000901",
                areaType: HideoutAreas.Workbench,
                endProductTpl: secretCraftProductTpl,
                locked: true,
                requirements:
                [
                    new Requirement { Type = "Area", AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2 },
                    new Requirement { Type = "QuestComplete", QuestId = new MongoId(thirstySecretsId) },
                ]));

            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var skillNames = new SkillDisplayNameResolver(displayNames);
            var phraseCatalog = new ServerPhraseCatalog(localeCatalog);
            var rewardExtractor = new TaskIndexRewardExtractor(displayNames, traderLocale, hideoutLocale, skillNames, phraseCatalog);
            var traders = new TradersTable();
            var assortUnlocks = new TraderTaskAssortUnlockIndex(traders, templates, static _ => "Prapor", static id => id, static id => id);
            var serviceUnlocks = new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Prapor", static (s, _) => s);
            var productionUnlocks = new HideoutTaskProductionUnlockIndex(
                logger,
                new HideoutProductionCatalogFileService(hideout, jsonUtil),
                hideoutLocale,
                displayNames);

            // Confirm HideoutTaskProductionUnlockIndex on its own returns the unrestricted recipe reward.
            Assert.Single(productionUnlocks.GetRewardsForTask(thirstySecretsId, "Unheard"));

            var questConfig = CreateEmptyQuestConfig();
            var runtimeState = new TaskIndexRuntimeState();
            var questHelper = CreateQuestHelperWithTemplates(templates, questConfig);
            var sourceReader = new SptQuestSourceReader(questHelper, runtimeState, logger);
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);

            var builder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "vis.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: new SptTaskConfigProvider(questConfig),
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: CreateEventTaskCatalogFileService(logger, questConfig, tempDir.FullName),
                mapLocale: mapLocale,
                traderLocale: traderLocale,
                taskAssortUnlockIndex: assortUnlocks,
                taskServiceUnlockIndex: serviceUnlocks,
                hideoutLocale: hideoutLocale,
                taskProductionUnlockIndex: productionUnlocks,
                taskSourceReader: sourceReader,
                rewardExtractor: rewardExtractor,
                logger: logger,
                displayNameResolver: displayNames);
            var treeBuilder = new TaskIndexTreeBuilder(rewardExtractor, assortUnlocks, serviceUnlocks, productionUnlocks);

            // Unheard profile ("Unheard" token vs "The Unheard Edition" reward exclusion) -> 0 ProductionScheme rewards in both index & tree!
            var unheardBuild = builder.Build(new TaskIndexBuildContext(RaidBoardVersions.ApiVersion, 79), "usec|Unheard");
            Assert.True(unheardBuild.Success);
            var unheardIndexTask = Assert.Single(unheardBuild.Dto.Tasks);
            Assert.Empty(unheardIndexTask.Rewards);

            var unheardTree = treeBuilder.BuildTreeFromIndex(unheardBuild.Dto, 1);
            var unheardTreeTask = Assert.Single(Assert.Single(unheardTree.Traders).Tasks);
            Assert.Empty(unheardTreeTask.Rewards);

            // Standard profile -> single deduplicated ProductionScheme reward present in both index & tree!
            var standardBuild = builder.Build(new TaskIndexBuildContext(RaidBoardVersions.ApiVersion, 79), "usec|standard");
            Assert.True(standardBuild.Success);
            var standardReward = Assert.Single(Assert.Single(standardBuild.Dto.Tasks).Rewards);
            Assert.Equal("ProductionScheme", standardReward.Type);
            Assert.Equal(secretCraftProductTpl, standardReward.SourceItemTpl);

            var standardTree = treeBuilder.BuildTreeFromIndex(standardBuild.Dto, 1);
            var standardTreeReward = Assert.Single(Assert.Single(Assert.Single(standardTree.Traders).Tasks).Rewards);
            Assert.Equal("ProductionScheme", standardTreeReward.Type);
            Assert.Equal(secretCraftProductTpl, standardTreeReward.SourceItemTpl);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static QuestHelper CreateQuestHelperWithTemplates(TemplateTable templates, QuestConfig questConfig)
        => new(
            TestLoggerFactory.Create<QuestHelper>(),
            templates,
            new TimeUtil(),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            questConfig,
            null!,
            null!,
            null!);
}
