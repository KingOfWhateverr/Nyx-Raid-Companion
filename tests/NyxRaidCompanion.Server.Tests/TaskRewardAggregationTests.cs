using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskRewardAggregationTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";

    [Fact]
    public void MultiRootItemRewardAndSeparateItemGrantsAggregateAccuratelyAndMergeIdempotently()
    {
        var (extractor, _, _) = CreateRewardExtractorStack();

        // Multi-root Item reward with value: 4 and 4 root items (StackObjectsCount: 1) -> Amount == 4 (NOT 16!)
        using var multiRootDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  {
                    "type": "Item",
                    "value": 4,
                    "findInRaid": true,
                    "items": [
                      { "_id": "r1", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r2", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r3", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r4", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "child-1", "_tpl": "590c2e1186f77425357b6124", "parentId": "r1", "slotId": "mod" }
                    ]
                  }
                ]
              }
            }
            """);

        var multiRootRewards = extractor.ExtractTaskSuccessRewards(multiRootDoc.RootElement, PraporId);
        var multiRootItem = Assert.Single(multiRootRewards);
        Assert.Equal("Item", multiRootItem.Type);
        Assert.Equal(4, multiRootItem.Amount);
        Assert.True(multiRootItem.FindInRaid);

        // Three separate Item grants of 1x LEDX in rewards.Success (Payback) aggregate to Amount == 3,
        // and MergeRewards(rewards, rewards) remains idempotent.
        using var paybackDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-1", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  },
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-2", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  },
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-3", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  }
                ]
              }
            }
            """);

        var paybackRewards = extractor.ExtractTaskSuccessRewards(paybackDoc.RootElement, PraporId);
        var ledxReward = Assert.Single(paybackRewards);
        Assert.Equal("Item", ledxReward.Type);
        Assert.Equal("LEDX Skin Transilluminator", ledxReward.Label);
        Assert.Equal(3, ledxReward.Amount);
        Assert.Equal("3x LEDX Skin Transilluminator", $"{ledxReward.Amount}x {ledxReward.Label}");

        var mergedIdempotent = extractor.MergeRewards(paybackRewards, paybackRewards);
        var mergedLedx = Assert.Single(mergedIdempotent);
        Assert.Equal(3, mergedLedx.Amount);
        Assert.Equal("LEDX Skin Transilluminator", mergedLedx.Label);
    }

    [Fact]
    public void StartedProductionSchemeDeduplicatesAgainstDerivedHideoutProductionUnlockWithSourceItemTpl()
    {
        const string taskId = "660000000000000000000001";
        var (extractor, localeCatalog, displayNames) = CreateRewardExtractorStack();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var jsonUtil = CreateJsonUtil();

        var hideout = CreateHideoutTable();
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "770000000000000000000001",
            areaType: HideoutAreas.Workbench,
            endProductTpl: AmmoTpl,
            locked: true,
            requirements:
            [
                new Requirement { Type = "Area", AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2 },
                new Requirement { Type = "QuestComplete", QuestId = new MongoId(taskId) },
            ]));

        var unlockIndex = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            displayNames);

        using var taskDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Started": [
                  {
                    "type": "ProductionScheme",
                    "traderId": 10,
                    "loyaltyLevel": 2,
                    "items": [ { "_id": "prod-root", "_tpl": "{{AmmoTpl}}" } ]
                  }
                ]
              }
            }
            """);

        var startedUnlocks = extractor.ExtractTaskStartedUnlockRewards(taskDoc.RootElement, PraporId);
        var startedScheme = Assert.Single(startedUnlocks);
        Assert.Equal("Started", startedScheme.Stage);
        Assert.Equal(AmmoTpl, startedScheme.SourceItemTpl);

        var derivedUnlocks = unlockIndex.GetRewardsForTask(taskId);
        var derivedScheme = Assert.Single(derivedUnlocks);
        Assert.Null(derivedScheme.Stage);
        Assert.Equal(AmmoTpl, derivedScheme.SourceItemTpl);

        var merged = extractor.MergeRewards(Array.Empty<TaskRewardDto>(), startedUnlocks, derivedUnlocks);
        var single = Assert.Single(merged);
        Assert.Equal("ProductionScheme", single.Type);
        Assert.Equal("Started", single.Stage);
        Assert.Equal(AmmoTpl, single.SourceItemTpl);
    }

    [Fact]
    public void EditionRestrictedRewardsAndTraderStandingResetLocalizationRespectProfileEditionAndActiveLocale()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-a-locale-");
        try
        {
            var (extractor, localeCatalog, _, settingsStore) = CreateSwitchableLocaleRewardExtractor(tempDir.FullName);

            // availableInGameEditions filters by profileEdition
            using var editionDoc = JsonDocument.Parse($$"""
                {
                  "rewards": {
                    "Success": [
                      {
                        "type": "Experience",
                        "value": 5000
                      },
                      {
                        "type": "Item",
                        "value": 1,
                        "availableInGameEditions": ["edge_of_darkness"],
                        "items": [ { "_id": "eod-item", "_tpl": "{{LedxTpl}}" } ]
                      }
                    ]
                  }
                }
                """);

            var standardRewards = extractor.ExtractTaskSuccessRewards(editionDoc.RootElement, PraporId, profileEdition: "standard");
            Assert.Single(standardRewards);
            Assert.Equal("Experience", standardRewards[0].Type);

            var eodRewards = extractor.ExtractTaskSuccessRewards(editionDoc.RootElement, PraporId, profileEdition: "edge_of_darkness");
            Assert.Equal(2, eodRewards.Count);
            Assert.Contains(eodRewards, static r => r.Type == "Item" && r.SourceItemTpl == LedxTpl);

            // TraderStandingReset formats localized non-English text when ActiveLocaleCode switches
            using var resetDoc = JsonDocument.Parse($$"""
                {
                  "rewards": {
                    "Fail": [
                      {
                        "type": "TraderStandingReset",
                        "target": "{{PraporId}}",
                        "value": 0.2
                      }
                    ]
                  }
                }
                """);

            var enReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal("Prapor reputation resets to 0.2", enReset.Label);

            settingsStore.Save(new LocaleSettingsStore.LocaleSettingsDto("fr"));
            localeCatalog.Refresh();
            Assert.Equal("fr", localeCatalog.ActiveLocaleCode);
            var frReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal(ServerPhraseCatalog.Format("fr", "reward.traderStandingReset", "Prapor", "0.2"), frReset.Label);
            Assert.NotEqual(enReset.Label, frReset.Label);

            settingsStore.Save(new LocaleSettingsStore.LocaleSettingsDto("ru"));
            localeCatalog.Refresh();
            Assert.Equal("ru", localeCatalog.ActiveLocaleCode);
            var ruReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal(ServerPhraseCatalog.Format("ru", "reward.traderStandingReset", "Прапор", "0.2"), ruReset.Label);
            Assert.NotEqual(enReset.Label, ruReset.Label);
            Assert.NotEqual(frReset.Label, ruReset.Label);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static (TaskIndexRewardExtractor Extractor, SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNames)
        CreateRewardExtractorStack()
    {
        var english = new GlobalLocaleDictionary
        {
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
            ["hideout_area_10_name"] = "Workbench",
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };
        var (localeCatalog, displayNames) = CreateLocalizationStack(english, traders: traders);

        var extractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames),
            new ServerPhraseCatalog(localeCatalog));

        return (extractor, localeCatalog, displayNames);
    }

    private static (
        TaskIndexRewardExtractor Extractor,
        SptLocaleCatalog LocaleCatalog,
        SptDisplayNameResolver DisplayNames,
        LocaleSettingsStore SettingsStore)
        CreateSwitchableLocaleRewardExtractor(string settingsDir)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var enDict = new GlobalLocaleDictionary
        {
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var frDict = new GlobalLocaleDictionary
        {
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var ruDict = new GlobalLocaleDictionary
        {
            [$"{PraporId} Nickname"] = "Прапор",
        };

        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => enDict, cacheValue: true),
                ["fr"] = new LazyLoad<GlobalLocaleDictionary>(() => frDict, cacheValue: true),
                ["ru"] = new LazyLoad<GlobalLocaleDictionary>(() => ruDict, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                ["fr"] = "Français",
                ["ru"] = "Русский",
            },
        };
        var localeService = new LocaleService(
            TestLoggerFactory.Create<LocaleService>(),
            localeTable,
            new LocaleConfig
            {
                GameLocale = "en",
                ServerLocale = "en",
                ServerSupportedLocales = ["en", "fr", "ru"],
                Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            });
        var discovery = new SptGlobalLocaleDiscovery(localeTable);
        var settingsStore = new LocaleSettingsStore(
            logger,
            discovery,
            static () => "en",
            IOPath.Combine(settingsDir, "locale.json"));
        var localeCatalog = new SptLocaleCatalog(logger, localeService, settingsStore);
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };
        var displayNames = CreateDisplayNames(localeCatalog, templates, traders);

        var extractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames),
            new ServerPhraseCatalog(localeCatalog));

        return (extractor, localeCatalog, displayNames, settingsStore);
    }
}
