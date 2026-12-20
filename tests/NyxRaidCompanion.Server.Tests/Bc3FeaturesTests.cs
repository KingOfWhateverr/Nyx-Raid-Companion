using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Prestige;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using SptPrestige = SPTarkov.Server.Core.Models.Eft.Common.Tables.Prestige;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class Bc3FeaturesTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FenceMasterPoolIsExcludedWithoutLiveStock(bool hasFenceService)
    {
        const string fence = "579dc571d53a0658a154fbec";
        const string prapor = "54cb50c76803fa8b248b4571";
        const string item = "544fb45d4bdc2dee738b4568";
        var traders = new TradersTable
        {
            [new MongoId(fence)] = CreateTrader(fence, "600000000000000000000001", item),
            [new MongoId(prapor)] = CreateTrader(prapor, "600000000000000000000002", item),
        };

        FenceService? service = null;
        if (hasFenceService)
        {
            var config = new TraderConfig
            {
                Fence = null!,
                UpdateTime = [new UpdateTime { TraderId = new MongoId(fence), Seconds = new MinMax<int>(60, 60) }],
            };
            service = new FenceService(TestLoggerFactory.Create<FenceService>(), null!, traders,
                new TimeUtil(), new RandomUtil(TestLoggerFactory.Create<RandomUtil>(), null!),
                null!, null!, null!, null!, config, null!);
            service.SetFenceAssort(new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [] });
            service.SetFenceDiscountAssort(new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [] });
        }

        var catalog = new SptTraderAssortOfferCatalog(traders, static id => id, static id => id,
            logError: message => Assert.Fail(message), fenceService: service);

        Assert.Equal(prapor, Assert.Single(catalog.GetOffersByTemplateIds()[item]).TraderId);
    }

    [Theory]
    [InlineData(20, 60)]
    [InlineData(60, 20)]
    public void BossSpawnsUseCanonicalMapsAndDisplayNames(int sandboxChance, int sandboxHighChance)
    {
        var locations = new LocationTable
        {
            Lighthouse2 = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            Bigmap = CreateLocation("BigMap", "bossBully", 35),
            Factory4Day = new Location(),
            Factory4Night = CreateLocation("factory4_night", "sectantPriest", 10),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = CreateLocation("sandbox", "bossKnight", sandboxChance),
            SandboxHigh = CreateLocation("sandbox_high", "bossKnight", sandboxHighChance),
            Base = new LocationsBase { Paths = [] },
        };

        var maps = new SptMapBossCatalog(locations).GetBossSpawnsByMap();

        Assert.Equal(3, maps.Count);
        Assert.Equal(new MapBossSpawnDto("bossBully", "Reshala", 35, false, null), Assert.Single(maps["bigmap"]));
        Assert.Equal(new MapBossSpawnDto("sectantPriest", "Cultists", 10, true, null),
            Assert.Single(maps["factory4_day"]));
        Assert.Equal(new MapBossSpawnDto("bossKnight", "The Goons", 60, false, null), Assert.Single(maps["sandbox"]));
    }

    [Fact]
    public void AchievementsHidePlaceholderConditionsAndHumanizeStatusEffects()
    {
        var templates = CreateTemplates();
        templates.Achievements.Add(CreateAchievement("675998a894008342eb04e47f") with
        {
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    Counter("600000000000000000000003", 10000,
                        new QuestConditionCounterCondition { ConditionType = "Kills", SavageRole = ["shooterBTR"] }),
                    Counter("600000000000000000000004", 1,
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "VisitPlace",
                            Target = new ListOrT<string>(["meh_50_visit_area_check_1"], null!),
                        }),
                    Counter("600000000000000000000005", 2,
                        new QuestConditionCounterCondition { ConditionType = "Kills", SavageRole = ["assault"] },
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "HealthEffect",
                            Target = new ListOrT<string>(null!, "Buffs_drink_vodka"),
                        }),
                ],
            },
        });

        var achievement = Assert.Single(CreateAchievementCatalog(templates).LoadAll());

        Assert.True(achievement.IsArchivedEvent);
        var condition = Assert.Single(achievement.Conditions);
        Assert.Contains("Alcohol", condition.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Buffs_drink_vodka", condition.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void VanillaAchievementWithSptTriggerDeduplicatesClothingRewardLabels()
    {
        const string clothing = "64ef3fa81a5f313cb144bf89";
        const string clothingVariant = "64ef3fa81a5f313cb144bf90";
        var templates = CreateTemplates();
        templates.CustomAchievements.Add(CreateAchievement("651413e9c31fcb0e163577c9") with
        {
            Rewards =
            [
                new Reward { Type = RewardType.CustomizationOffer, Target = clothing },
                new Reward { Type = RewardType.CustomizationOffer, Target = clothingVariant },
            ],
        });
        var locale = new GlobalLocaleDictionary
        {
            [$"{clothing} Name"] = "USEC Predator",
            [$"{clothingVariant} Name"] = "USEC Predator",
        };

        var achievement = Assert.Single(CreateAchievementCatalog(templates, locale).LoadAll());

        Assert.False(achievement.IsCustom);
        var reward = Assert.Single(achievement.Rewards);
        Assert.Equal("CustomizationUnlock", reward.Type);
        Assert.Equal("USEC Predator", reward.Label);
    }

    [Fact]
    public void PrestigeSummaryShowsCurrentTierAndNextTierConditionProgress()
    {
        const string nextTierId = "600000000000000000000007";
        var templates = CreateTemplates(new SptPrestige
        {
            Elements =
            [
                new PrestigeElement { Id = "600000000000000000000006" },
                new PrestigeElement
                {
                    Id = nextTierId,
                    Conditions =
                    [
                        new QuestCondition
                        {
                            Id = new MongoId("600000000000000000000008"),
                            DynamicLocale = false,
                            ConditionType = "Level",
                            CompareMethod = ">=",
                            Value = 30,
                        },
                        new QuestCondition
                        {
                            Id = new MongoId("600000000000000000000009"),
                            DynamicLocale = false,
                            ConditionType = "Level",
                            CompareMethod = ">=",
                            Value = 50,
                        },
                    ],
                },
            ],
        });
        var pmc = new PmcData { Info = new Info { Level = 42 } };
        var profile = new SelectedPmcProfileResult(("profile", pmc));
        var state = new PmcLiveConditionState(profile, PmcProfileReader.ExtractTraderInfos(pmc), new Dictionary<string, TaskStatus>());

        var summary = new SptPrestigeCatalog(templates).Build(profile, state, 1, null);

        Assert.NotNull(summary);
        Assert.Equal(1, summary.CurrentLevel);
        Assert.Equal(2, summary.MaxLevel);
        var tier = Assert.IsType<PrestigeTierDto>(summary.NextTier);
        Assert.Equal(nextTierId, tier.Id);
        Assert.Equal(2, tier.Level);
        Assert.Equal(1, tier.MetCount);
        Assert.Equal(2, tier.TotalCount);
        Assert.Collection(tier.Conditions,
            met => Assert.True(met.IsMet),
            pending => Assert.Equal(new PrestigeConditionProgressDto(
                "600000000000000000000009", "Level", 42, 50, false), pending));
    }

    private static Trader CreateTrader(string traderId, string offerId, string item)
    {
        var id = new MongoId(offerId);
        return new Trader
        {
            Base = new TraderBase { Id = new MongoId(traderId) },
            Dialogue = [],
            QuestAssort = [],
            Assort = new TraderAssort
            {
                Items = [new Item { Id = id, Template = new MongoId(item), ParentId = "hideout" }],
                BarterScheme = new()
                {
                    [id] = [[new BarterScheme { Template = new MongoId("5449016a4bdc2d6f028b456f"), Count = 1000 }]],
                },
                LoyalLevelItems = new() { [id] = 1 },
            },
        };
    }

    private static Location CreateLocation(string id, string boss, double chance) => new()
    {
        Base = System.Activator.CreateInstance<LocationBase>() with
        {
            Id = id,
            BossLocationSpawn = [new BossLocationSpawn { BossName = boss, BossChance = chance }],
        },
    };

    private static QuestCondition Counter(string id, double value, params QuestConditionCounterCondition[] conditions) => new()
    {
        Id = new MongoId(id),
        DynamicLocale = false,
        ConditionType = "CounterCreator",
        Value = value,
        Counter = new QuestConditionCounter { Id = default!, Conditions = [.. conditions] },
    };

    private static Achievement CreateAchievement(string id) => new()
    {
        AssetPath = default!,
        InstantComplete = default!,
        ShowNotificationsInGame = default!,
        ShowProgress = default!,
        prefab = default!,
        Id = new MongoId(id),
        Index = 1,
        ImageUrl = string.Empty,
        Rewards = [],
        Conditions = new AchievementQuestConditionTypes { AvailableForFinish = [] },
        Rarity = "Common",
        Hidden = false,
        ShowConditions = true,
        ProgressBarEnabled = true,
        Side = "All",
    };

    private static TemplateTable CreateTemplates(SptPrestige? prestige = null) => new()
    {
        Character = [],
        CustomisationStorage = [],
        Items = [],
        Prestige = prestige!,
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

    private static SptAchievementCatalog CreateAchievementCatalog(TemplateTable templates, GlobalLocaleDictionary? english = null)
    {
        var localeTable = new LocaleTable
        {
            Global = new() { ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => english ?? [], cacheValue: true) },
            Menu = [],
            Languages = new() { ["en"] = "English" },
        };
        var locales = new SptLocaleCatalog(TestLoggerFactory.Create<NyxRaidCompanionMod>(),
            new LocaleService(TestLoggerFactory.Create<LocaleService>(), localeTable, new LocaleConfig
            {
                GameLocale = "en",
                ServerLocale = "en",
                ServerSupportedLocales = ["en"],
                Fallbacks = [],
            }));
        var fallback = new GlobalLocaleFallbackScanner(locales);
        var names = new SptDisplayNameResolver(locales, new TaskLocaleTextResolver(locales),
            new ItemDisplayNameResolver(locales, new SptItemTemplateCatalog(templates)),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(locales, fallback), new AchievementDisplayNameResolver(locales, fallback));
        var rewards = new TaskIndexRewardExtractor(names, new TraderLocaleResolver(locales),
            new HideoutLocaleResolver(locales), new SkillDisplayNameResolver(names));
        return new SptAchievementCatalog(templates, new JsonUtil([new SptJsonConverterRegistrator()]),
            names, rewards, new MapLocaleResolver(locales));
    }
}
