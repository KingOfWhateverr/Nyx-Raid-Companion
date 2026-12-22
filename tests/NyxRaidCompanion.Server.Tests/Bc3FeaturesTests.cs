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
    [Fact]
    public void LiveConditionsAcceptWideAndJsonNumbersAndRejectOverflowingInts()
    {
        var pmc = new
        {
            Variables = new Dictionary<string, object> { ["long"] = 42L, ["double"] = 2.5, ["json"] = System.Text.Json.JsonSerializer.SerializeToElement(9.5) },
            Overflow = (long)int.MaxValue + 1
        };
        var state = new PmcLiveConditionState(new SelectedPmcProfileResult(("id", pmc)), [], new Dictionary<string, TaskStatus>());
        Assert.Equal(42, state.Evaluate("GlobalVariableValue", new("long", 100, ">="))?.Current);
        Assert.Equal(2.5, state.Evaluate("GlobalVariableValue", new("double", 100, ">="))?.Current);
        Assert.Equal(9.5, state.Evaluate("GlobalVariableValue", new("json", 100, ">="))?.Current);
        Assert.Null(ProfileValueReader.TryGetInt(pmc, "Overflow"));
    }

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

    [Fact]
    public void PrestigeCatalogLocalizesAllSixTiersAndSkipsStubs()
    {
        const string story = "68da33fe00868edcb6025ac4";
        var templates = CreateTemplates(new SptPrestige
        {
            Elements = Enumerable.Range(1, 6).Select(level => new PrestigeElement
            {
                Id = level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Conditions =
                [
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "Quest", Target = new ListOrT<string>(null!, story), Status = [QuestStatusEnum.Success] },
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "HideoutArea", AreaType = (SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas)11, Value = 1 },
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "Skill", Target = new ListOrT<string>(null!, "Strength"), Value = 2 }
                ],
                Rewards = [new Reward { Type = RewardType.Stub }, new Reward { Type = RewardType.Tarcoin, Value = 50 }]
            }).ToList()
        });
        templates.Quests[story] = Activator.CreateInstance<Quest>() with
        {
            Localization = new() { ["en"] = new() { [$"{story} name"] = "The Ticket" } }
        };
        var (locales, names) = CreateNames(templates, new GlobalLocaleDictionary
        {
            ["hideout_area_11_name"] = "Local area",
            ["Strength"] = "Local strength"
        });
        var profile = new SelectedPmcProfileResult(("id", new PmcData()));
        var state = new PmcLiveConditionState(profile, [], new Dictionary<string, TaskStatus> { [story] = TaskStatus.Success });
        var catalog = new SptPrestigeCatalog(templates, hideoutLocale: new HideoutLocaleResolver(locales),
            skillDisplayNames: new SkillDisplayNameResolver(names));
        for (var level = 0; level < 6; level++)
        {
            var summary = catalog.Build(profile, state, level, names)!;
            Assert.Equal(6, summary.AllTiers!.Count);
            var tier = summary.NextTier!;
            Assert.Equal(level + 1, tier.Level);
            Assert.True(tier.Conditions[0].IsMet);
            Assert.Equal(["The Ticket", "Local area", "Local strength"], tier.Conditions.Select(c => c.Label));
            Assert.Equal(new PrestigeRewardDto("Tarcoin", "Tarcoin", 50), Assert.Single(tier.Rewards!));
            Assert.Equal(tier.Rewards, summary.AllTiers[level].Rewards);
        }
        Assert.Null(catalog.Build(profile, state, 6, names)!.NextTier);
    }

    [Fact]
    public void PrestigeIconPrefersRouteOverAlternateDiskExtension()
    {
        var directory = System.IO.Path.Combine(AppContext.BaseDirectory, "SPT_Data", "images", "prestige");
        Directory.CreateDirectory(directory);
        var stem = Guid.NewGuid().ToString("N");
        var jpg = System.IO.Path.Combine(directory, stem + ".jpg");
        var webp = System.IO.Path.Combine(directory, stem + ".webp");
        try
        {
            File.WriteAllBytes(jpg, [1]);
            File.WriteAllBytes(webp, [2]);
            var templates = CreateTemplates(new SptPrestige
            {
                Elements = [new PrestigeElement { Id = "tier", Image = $"/files/prestige/{stem}.png" }]
            });
            var routes = new SPTarkov.Server.Core.Services.Image.ImageRouterService();
            var resolver = new PrestigeIconResolver(templates, routes, new FileUtil());
            Assert.True(resolver.TryGetIconFilePath("tier", out var disk));
            Assert.Equal(jpg, disk);
            routes.AddRoute($"/files/prestige/{stem}", webp);
            Assert.True(resolver.TryGetIconFilePath("tier", out var routed));
            Assert.Equal(webp, routed);
        }
        finally
        {
            File.Delete(jpg);
            File.Delete(webp);
        }
    }

    [Theory]
    [InlineData("68d3fe84757f8967ec09099b", true)]
    [InlineData("68d3ff840531ed76e808866c", true)]
    [InlineData("6912168c52ddd29bf002d37a", false)]
    [InlineData("651417d6ec10ff011f17cc31", false)]
    public void VanillaTriggersOnlyStripPrestigeBlocks(string id, bool prestige)
    {
        var templates = CreateTemplates();
        var achievement = CreateAchievement(id);
        achievement.Conditions!.AvailableForFinish!.Add(new QuestCondition
        {
            DynamicLocale = false,
            ConditionType = "Block",
            Id = new MongoId(id)
        });
        templates.CustomAchievements.Add(achievement);
        var entry = Assert.Single(CreateAchievementCatalog(templates).LoadAll());
        Assert.False(entry.IsCustom);
        Assert.Equal(!prestige, entry.ProgressBarEnabled);
        Assert.Equal(prestige, entry.Conditions.Count == 0);
    }

    [Fact]
    public void ArchivedDuckHuntHidesItsPlaceholderBlock()
    {
        const string id = "6984ab58ee0ae2c0d5075f33";
        var templates = CreateTemplates();
        var achievement = CreateAchievement(id);
        achievement.Conditions!.AvailableForFinish!.Add(new QuestCondition
        {
            DynamicLocale = false,
            ConditionType = "Block",
            Id = new MongoId(id)
        });
        templates.Achievements.Add(achievement);
        var entry = Assert.Single(CreateAchievementCatalog(templates).LoadAll());
        Assert.True(entry.IsArchivedEvent);
        Assert.False(entry.ProgressBarEnabled);
        Assert.Empty(entry.Conditions);
    }

    [Fact]
    public void LiveStateReadsProfileVariablesStashLeagueAndLocations()
    {
        const string group = "6916913beb80878779ec9b2b";
        const string first = "691690f0636d76792f8e7e4f";
        const string second = "69169111475c258cb813c465";
        var templates = CreateTemplates();
        templates.VariableGroups.Add(new() { Id = group, Variables = [first, second] });
        templates.LeagueRanks.Add(new() { Name = "league_rank_test", Picture = "", Rewards = [] });
        var (_, names) = CreateNames(templates, new GlobalLocaleDictionary { ["league_rank_test name"] = "Rookie" });
        var profile = new SelectedPmcProfileResult(("id", new
        {
            Info = new { PrestigeLevel = 4 },
            Variables = new Dictionary<MongoId, int> { [first] = 2, [second] = 3 },
            CompletableItems = new Dictionary<MongoId, bool> { [first] = true, [second] = false },
            Inventory = new { Stash = "stash", Items = new[] { new { Id = "stack", Template = first, ParentId = "stash", Upd = new { StackObjectsCount = 7 } } } },
            LeagueRank = 1,
            LeagueMaxRank = 3,
            UnlockedLocations = new List<string> { "Customs", "bigmap" }
        }));
        var state = new PmcLiveConditionState(profile, [], new Dictionary<string, TaskStatus>(), templates);
        Assert.True(state.Evaluate("PrestigeLevel", new(null, 4, ">="))?.IsComplete);
        Assert.Equal(2, state.Evaluate("GlobalVariableValue", new(first, 10, ">="))?.Current);
        Assert.Equal(5, state.Evaluate("GlobalVariableValue", new(group, 10, ">="))?.Current);
        Assert.True(state.Evaluate("CompletableItem", new(first, 1, ">="))?.IsComplete);
        Assert.False(state.Evaluate("CompletableItem", new(second, 1, ">="))?.IsComplete);
        Assert.Equal(7, state.Evaluate("HasItem", new(first, 10, ">="))?.Current);
        var dto = ProfileTaskStatusSnapshotProvider.ReadProgression(profile, templates, names);
        Assert.Equal(1, dto.LeagueRank);
        Assert.Equal(3, dto.LeagueMaxRank);
        Assert.Equal("Rookie", dto.LeagueRankName);
        Assert.Equal("bigmap", Assert.Single(dto.UnlockedLocations!));

        static string Version(TaskStatusProfileDto profile) => ProfileTaskStatusSnapshotProvider.ComputeStatusVersion(
            TaskStatusVersionKeys.Empty, "id", "", "", 1, [], new Dictionary<string, TaskStatus>(),
            new Dictionary<string, IReadOnlyCollection<string>>(), new Dictionary<string, int>(), "index", profile: profile);

        var version = Version(dto);
        Assert.NotEqual(version, Version(dto with { LeagueRank = 2 }));
        Assert.NotEqual(version, Version(dto with { LeagueMaxRank = 4 }));
        Assert.NotEqual(version, Version(dto with { LeagueRankName = "Recruit" }));
        Assert.NotEqual(version, Version(dto with { UnlockedLocations = ["woods"] }));
    }

    [Fact]
    public void TraderAccessAndFixedDailyGroupsUseSptData()
    {
        const string id = "6916913beb80878779ec9b2b";
        var trader = CreateTrader(id, id, id);
        trader.Base.UnlockedByDefault = false;
        var provider = new ProfileTaskStatusSnapshotProvider(null!, null!, null!, null!, tradersTable: new TradersTable { [id] = trader });
        Assert.Equal(id, Assert.Single(provider.GetTraderIdsByDefaultAccess(false)));
        trader.Base.UnlockedByDefault = true;
        Assert.Empty(provider.GetTraderIdsByDefaultAccess(false));
        var group = new PmcDataRepeatableQuest
        {
            Name = "Daily_icebreaker",
            ActiveQuests = [Activator.CreateInstance<RepeatableQuest>()],
            InactiveQuests = [],
            ChangeRequirement = []
        };
        var daily = Assert.Single(RepeatableTaskConditionReader.EnumerateActiveTasks(new PmcData { RepeatableQuests = [group] }));
        Assert.Equal("daily", daily.Category);
        Assert.Same(group.ActiveQuests[0], daily.Task);
    }

    [Theory]
    [InlineData("{\"requiredLevel\":2,\"areaType\":\"Heating\"}")]
    [InlineData("{\"requiredLevel\":2,\"areaType\":5}")]
    public void HideoutRequirementAcceptsAreaNameAndNumber(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var (locales, names) = CreateNames(CreateTemplates(), []);
        var provider = new ProfileHideoutProgressSnapshotProvider(null!, null!, new HideoutLocaleResolver(locales),
            names, null!, new SkillDisplayNameResolver(names), null!);
        var requirements = provider.EvaluateRequirements(
            [
                new("Area", document.RootElement),
                new("GameVersion", System.Text.Json.JsonSerializer.SerializeToElement(new { gameVersions = new List<string> { "Unheard" } })),
                new("HasItem", System.Text.Json.JsonSerializer.SerializeToElement(new { target = new List<string> { "kit" }, value = 2 })),
                new("PrestigeLevel", System.Text.Json.JsonSerializer.SerializeToElement(new { value = 3 }))
            ],
            new Dictionary<int, (int, bool, long?)> { [5] = (2, false, null) },
            new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int> { ["kit"] = 2 },
            new Dictionary<string, int>(), prestigeLevel: 3, edition: "unheard_edition");
        Assert.Equal(5, requirements[0].AreaType);
        Assert.Equal(4, requirements.Count);
        Assert.All(requirements, requirement => Assert.True(requirement.IsMet));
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
        var (locales, names) = CreateNames(templates, english);
        var rewards = new TaskIndexRewardExtractor(names, new TraderLocaleResolver(locales),
            new HideoutLocaleResolver(locales), new SkillDisplayNameResolver(names));
        return new SptAchievementCatalog(templates, new JsonUtil([new SptJsonConverterRegistrator()]),
            names, rewards, new MapLocaleResolver(locales));
    }

    internal static (SptLocaleCatalog, SptDisplayNameResolver) CreateNames(TemplateTable templates, GlobalLocaleDictionary? english)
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
        return (locales, names);
    }
}
