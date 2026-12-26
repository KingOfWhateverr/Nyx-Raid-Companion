using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class LocalizedObjectiveTests
{
    private static readonly string[] Comparisons = ["<", "<=", ">", ">=", "==", "!="];
    private const string ProfileAId = "111111111111111111111111";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";

    [Fact]
    public void TraderStandingUsesLocalizedNickname() => ForEachLocale((code, indexBuilder, _, _) =>
    {
        var expectedNick = string.Equals(code, "ru", StringComparison.OrdinalIgnoreCase)
            ? "Прапор"
            : $"Prapor_{code}";

        // TraderStanding comparisons resolve trader nickname instead of raw 24-hex trader ID.
        foreach (var op in Comparisons)
        {
            var standingLeaf = new TaskIndexObjectiveLeafDto(
                ObjectiveId: "q:c-standing",
                ConditionId: "c-standing",
                ConditionGuid: null,
                MissingConditionGuid: true,
                ConditionType: "TraderStanding",
                Depth: 0,
                Path: "root[0]",
                Target: PraporId,
                LiveCondition: new TaskLiveConditionDto(PraporId, 0.25d, op));
            var standingText = indexBuilder.TryBuildTraderStandingObjectiveText(standingLeaf, code);
            Assert.False(string.IsNullOrWhiteSpace(standingText));
            Assert.Contains(expectedNick, standingText!, StringComparison.Ordinal);
            Assert.DoesNotContain(PraporId, standingText!, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("0.25", standingText!, StringComparison.Ordinal);
        }
    });

    [Fact]
    public void RepeatableObjectivesUseLocalizedItems() => ForEachLocale((code, _, statusProvider, _) =>
    {
        var statusSnapshot = statusProvider.BuildStatusSnapshot(ProfileAId);
        var repeatable = Assert.Single(statusSnapshot.RepeatableTasks!);
        Assert.Equal(ServerPhraseCatalog.Get(code, "repeatable.title_elimination"), repeatable.Title);
        Assert.Equal(2, repeatable.Objectives.Count);
        Assert.Contains("5", repeatable.Objectives[0].Text, StringComparison.Ordinal);
        Assert.Contains($"Salewa_{code}", repeatable.Objectives[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", repeatable.Objectives[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", repeatable.Objectives[1].Text, StringComparison.Ordinal);
    });

    [Fact]
    public void AchievementCountersUseLocalizedMaps() => ForEachLocale((code, _, _, achievementCatalog) =>
    {
        var ach = Assert.Single(achievementCatalog.LoadAll());
        Assert.Equal(3, ach.Conditions.Count);
        foreach (var cond in ach.Conditions)
        {
            Assert.False(string.IsNullOrWhiteSpace(cond.Text));
            Assert.DoesNotContain("achievement.", cond.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("{0}", cond.Text, StringComparison.Ordinal);
            Assert.Contains($"Customs_{code}", cond.Text, StringComparison.Ordinal);
        }
    });

    [Fact]
    public void WeaponCategorySummaryOrNullGroupsMultiWeaponClassesAndSkipsSingleWeapon()
    {
        const string shotgunParent = "5447b6094bdc2dc3278b4567";
        const string carbineParent = "5447b5fc4bdc2d87278b4567";
        const string smgParent = "5447b5e04bdc2d62278b4567";
        const string mp133 = "54491c4f4bdc2db1078b4568";
        const string mp153 = "56dee2bdd2720bc8328b4567";
        const string sks = "574d967124597745970e7c94";
        const string mp5 = "5926bb2186f7744b1c6c6e60";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(mp133)] = new TemplateItem { Id = new MongoId(mp133), Parent = new MongoId(shotgunParent), Properties = new TemplateItemProperties() };
        templates.Items[new MongoId(mp153)] = new TemplateItem { Id = new MongoId(mp153), Parent = new MongoId(shotgunParent), Properties = new TemplateItemProperties() };
        templates.Items[new MongoId(sks)] = new TemplateItem { Id = new MongoId(sks), Parent = new MongoId(carbineParent), Properties = new TemplateItemProperties() };
        templates.Items[new MongoId(mp5)] = new TemplateItem { Id = new MongoId(mp5), Parent = new MongoId(smgParent), Properties = new TemplateItemProperties() };

        var (localeCatalog, _) = CreateLocalizationStack(
            new TradersTable(),
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{shotgunParent} Name"] = "Shotgun",
                    [$"{carbineParent} Name"] = "Assault carbine",
                    [$"{smgParent} Name"] = "SMG",
                },
            });

        var resolver = new ItemDisplayNameResolver(localeCatalog, new SptItemTemplateCatalog(templates));

        Assert.Null(resolver.WeaponCategorySummaryOrNull([mp133]));
        Assert.Equal("Shotgun (2)", resolver.WeaponCategorySummaryOrNull([mp133, mp153]));
        Assert.Equal("Shotgun / Assault carbine (3)", resolver.WeaponCategorySummaryOrNull([mp133, mp153, sks]));
        Assert.Equal("Shotgun / Assault carbine +1 (4)", resolver.WeaponCategorySummaryOrNull([mp133, mp153, sks, mp5]));
    }
    private static void ForEachLocale(Action<string, TaskIndexBuilder, ProfileTaskStatusSnapshotProvider, SptAchievementCatalog> verify)
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-phrases-");
        try
        {
            var supportedLocales = ServerPhraseCatalog.SupportedLocaleCodes
                .OrderBy(static code => code, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Equal(17, supportedLocales.Length);
            Assert.Equal(
                ["ch", "cz", "en", "es", "es-mx", "fr", "ge", "hu", "it", "jp", "kr", "pl", "po", "ro", "ru", "sk", "tu"],
                supportedLocales);

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var globalLocales = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase);
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var code in supportedLocales)
            {
                var localizedTraderNick = string.Equals(code, "ru", StringComparison.OrdinalIgnoreCase)
                    ? "Прапор"
                    : $"Prapor_{code}";
                var dict = new GlobalLocaleDictionary
                {
                    [$"{PraporId} Nickname"] = localizedTraderNick,
                    [$"{SalewaTpl} Name"] = $"Salewa_{code}",
                    ["bigmap"] = $"Customs_{code}",
                    ["zone_dorm_314"] = $"MarkedRoom_{code}",
                };
                globalLocales[code] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true);
                languages[code] = code;
            }

            var localeTable = new LocaleTable
            {
                Global = globalLocales,
                Menu = [],
                Languages = languages,
            };
            var localeService = new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = supportedLocales.ToHashSet(StringComparer.OrdinalIgnoreCase),
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                });
            var discovery = new SptGlobalLocaleDiscovery(localeTable);
            var settingsStore = new LocaleSettingsStore(
                logger,
                discovery,
                static () => "en",
                IOPath.Combine(tempDir.FullName, "locale.json"));
            var localeCatalog = new SptLocaleCatalog(logger, localeService, settingsStore);
            var achievementsList = new List<Achievement>();
            var templates = CreateEmptyTemplateTable(achievements: achievementsList);
            var itemCatalog = new SptItemTemplateCatalog(templates);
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
            var displayNames = CreateDisplayNames(localeCatalog, itemCatalog, traders);
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var phraseCatalog = new ServerPhraseCatalog(localeCatalog);
            var rewardExtractor = new TaskIndexRewardExtractor(
                displayNames,
                traderLocale,
                hideoutLocale,
                new SkillDisplayNameResolver(displayNames),
                phraseCatalog);
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);

            var indexBuilder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: null!,
                seasonalVisibility: null!,
                taskConfig: null!,
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: null!,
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

            const string achievementId = "660000000000000000000b01";
            var achievementJson = $$"""
                {
                  "id": "{{achievementId}}",
                  "imageUrl": "",
                  "assetPath": "",
                  "rewards": [],
                  "conditions": {
                    "availableForFinish": [
                      {
                        "id": "660000000000000000000b11",
                        "dynamicLocale": false,
                        "conditionType": "CounterCreator",
                        "value": 3,
                        "counter": {
                          "id": "660000000000000000000b12",
                          "conditions": [
                            { "id": "660000000000000000000b13", "dynamicLocale": false, "conditionType": "Location", "target": ["bigmap"] },
                            { "id": "660000000000000000000b14", "dynamicLocale": false, "conditionType": "Kills", "target": "Savage" },
                            { "id": "660000000000000000000b15", "dynamicLocale": false, "conditionType": "HealthEffect", "effects": ["Flashed"] }
                          ]
                        }
                      },
                      {
                        "id": "660000000000000000000b21",
                        "dynamicLocale": false,
                        "conditionType": "CounterCreator",
                        "value": 2,
                        "counter": {
                          "id": "660000000000000000000b22",
                          "conditions": [
                            { "id": "660000000000000000000b23", "dynamicLocale": false, "conditionType": "Location", "target": ["bigmap"] },
                            { "id": "660000000000000000000b24", "dynamicLocale": false, "conditionType": "ExitStatus", "status": ["Survived"] },
                            { "id": "660000000000000000000b25", "dynamicLocale": false, "conditionType": "ExitName", "exitName": "ZB-1011" }
                          ]
                        }
                      },
                      {
                        "id": "660000000000000000000b31",
                        "dynamicLocale": false,
                        "conditionType": "CounterCreator",
                        "value": 1,
                        "counter": {
                          "id": "660000000000000000000b32",
                          "conditions": [
                            { "id": "660000000000000000000b33", "dynamicLocale": false, "conditionType": "Location", "target": ["bigmap"] },
                            { "id": "660000000000000000000b34", "dynamicLocale": false, "conditionType": "VisitPlace", "target": "zone_dorm_314" }
                          ]
                        }
                      }
                    ]
                  },
                  "instantComplete": false,
                  "showNotificationsInGame": true,
                  "showProgress": true,
                  "prefab": "",
                  "rarity": "Rare",
                  "hidden": false,
                  "showConditions": true,
                  "progressBarEnabled": true,
                  "side": "Pmc",
                  "index": 1
                }
                """;
            achievementsList.Add(jsonUtil.Deserialize<Achievement>(achievementJson)!);
            var achievementCatalog = new SptAchievementCatalog(templates, jsonUtil, displayNames, rewardExtractor, mapLocale);

            var pmc = new PmcData
            {
                Info = new SptInfo { Nickname = "Polyglot", Side = "Usec", Level = 30, GameVersion = "standard" },
                RepeatableQuests =
                [
                    new PmcDataRepeatableQuest
                    {
                        Name = "Daily",
                        ChangeRequirement = [],
                        InactiveQuests = [],
                        ActiveQuests =
                        [
                            Activator.CreateInstance<RepeatableQuest>() with
                            {
                                Id = new MongoId("710000000000000000000101"),
                                CanShowNotificationsInGame = false,
                                TraderId = new MongoId(PraporId),
                                Location = "bigmap",
                                Name = string.Empty,
                                Description = string.Empty,
                                Image = string.Empty,
                                Side = "Pmc",
                                Restartable = true,
                                Type = QuestTypeEnum.Elimination,
                                ChangeCost = [],
                                Rewards = new Dictionary<string, List<Reward>> { ["Success"] = [] },
                                Conditions = new QuestConditionTypes
                                {
                                    Started = [],
                                    AvailableForStart = [],
                                    Success = [],
                                    Fail = [],
                                    AvailableForFinish =
                                    [
                                        new QuestCondition
                                        {
                                            Id = new MongoId("720000000000000000000101"),
                                            DynamicLocale = false,
                                            ConditionType = "Kills",
                                            Target = new ListOrT<string>(null!, "Savage"),
                                            Value = 5d,
                                        },
                                        new QuestCondition
                                        {
                                            Id = new MongoId("720000000000000000000102"),
                                            DynamicLocale = false,
                                            ConditionType = "FindItem",
                                            Target = new ListOrT<string>([SalewaTpl], null!),
                                            OnlyFoundInRaid = true,
                                            Value = 2d,
                                        },
                                    ],
                                },
                            },
                        ],
                    },
                ],
            };

            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "sel.json"),
                new SptProfile
                {
                    ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                    CharacterData = new Characters { PmcData = pmc },
                });
            var tree = CreateEmptyTree("idx-phrases");
            var indexProvider = CreatePreloadedTaskIndexProvider(tree, tempDir.FullName, jsonUtil, logger);
            var snapshotCache = new RaidBoardSnapshotCache();
            var statusProvider = new ProfileTaskStatusSnapshotProvider(
                profileResolver,
                indexProvider,
                new TaskStatusVersionCache(),
                snapshotCache,
                jsonUtil,
                assigner,
                displayNames,
                traderLocale,
                rewardExtractor,
                mapLocale,
                logger,
                phraseCatalog);

            foreach (var code in supportedLocales)
            {
                settingsStore.Save(new LocaleSettingsStore.LocaleSettingsDto(code));
                localeCatalog.Refresh();
                achievementCatalog.Invalidate();
                snapshotCache.Clear();
                Assert.Equal(code, localeCatalog.ActiveLocaleCode);
                verify(code, indexBuilder, statusProvider, achievementCatalog);
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
