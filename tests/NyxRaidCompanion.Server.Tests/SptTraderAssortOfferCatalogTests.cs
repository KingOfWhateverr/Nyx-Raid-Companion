using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptTraderAssortOfferCatalogTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string PeacekeeperId = "5935c25fb3acc3127c3d8cd9";
    private const string SkierId = "58330581ace78e27b8b10cee";
    private const string RefId = "6617beeaa9cfa777ca915b7c";

    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string DollarsTpl = "5696686a4bdc2da3298b456a";
    private const string EurosTpl = "569668774bdc2da2298b4568";
    private const string GpCoinTpl = "5d235b4d86f7742e017bc88a";
    private const string DogtagBearTpl = "59f32bb586f774757e1e8442";
    private const string BoltsTpl = "57347c77245977448d35f6e2";

    private const string TargetItemTpl = "544fb45d4bdc2dee738b4568";
    private const string GunsmithBaseTpl = "5447a9cd4bdc2dbd208b4567";
    private const string GunsmithModTpl = "55d4887d4bdc2d962f8b4570";
    private const string RewardItemTpl = "544fb25a4bdc2dfb738b4567";
    private const string StartingItemTpl = "590c678286f77426c9660122";
    private const string HideoutUpgradeItemTpl = "590c311186f77424d1667482";
    private const string CraftEndProductTpl = "5734770f24597738025ee254";
    private const string CraftIngredientTpl = "573476d324597737da2adc13";
    private const string CraftToolTpl = "590c2e1186f77425357b6124";
    private const string UnrelatedAssortTpl = "57347ca924597744596b4e71";

    [Fact]
    public void CashOffersUseHandbookOrFallbackRatesForRaidAndExfilLookups()
    {
        const string rubOfferId = "600000000000000000000081";
        const string usdOfferId = "600000000000000000000082";
        const string euroOfferId = "600000000000000000000083";
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId) },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items = [
                        new Item { Id = new MongoId(rubOfferId), Template = new MongoId(TargetItemTpl), ParentId = "hideout" },
                        new Item { Id = new MongoId(usdOfferId), Template = new MongoId(TargetItemTpl), ParentId = "hideout" },
                        new Item { Id = new MongoId(euroOfferId), Template = new MongoId(GunsmithModTpl), ParentId = "hideout" },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(rubOfferId)] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 95000 }]],
                        [new MongoId(usdOfferId)] = [[new BarterScheme { Template = new MongoId(DollarsTpl), Count = 1000 }]],
                        [new MongoId(euroOfferId)] = [[new BarterScheme { Template = new MongoId(EurosTpl), Count = 50 }]],
                    },
                },
            },
        };
        var constraints = new TaskRaidConstraintsDto(WeaponModGroups: [[GunsmithModTpl]]);
        var fallback = new SptTraderAssortOfferCatalog(traders, static id => id, static id => id);
        var offers = fallback.GetOffersByTemplateIds(raidConstraints: [constraints], exfilRequiredItemTpls: [TargetItemTpl]);
        Assert.Equal([rubOfferId, usdOfferId], offers[TargetItemTpl].Select(static offer => offer.AssortId));
        Assert.Equal(euroOfferId, Assert.Single(offers[GunsmithModTpl]).AssortId);

        var templates = new TemplateTable
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = new HandbookBase { Categories = [], Items = [new HandbookItem { Id = new MongoId(DollarsTpl), Price = 90 }] },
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
        var handbook = new SptTraderAssortOfferCatalog(traders, static id => id, static id => id, templates: templates);
        var normalized = handbook.GetOffersByTemplateIds(new HashSet<string> { TargetItemTpl })[TargetItemTpl];
        Assert.Equal([usdOfferId, rubOfferId], normalized.Select(static offer => offer.AssortId));
        Assert.Equal(90000d, normalized[0].RoubleEquivalent);
    }

    [Fact]
    public void CatalogIsRegisteredAsSingletonAndMapsCashBarterDogtagsLoyaltyAndTaskAssort()
    {
        var injectable = typeof(SptTraderAssortOfferCatalog).GetCustomAttribute<Injectable>();
        Assert.NotNull(injectable);
        Assert.Equal(InjectionType.Singleton, injectable.InjectionType);

        const string roublesAssortId = "600000000000000000000001";
        const string dollarsAssortId = "600000000000000000000002";
        const string eurosAssortId = "600000000000000000000003";
        const string gpCoinAssortId = "600000000000000000000004";
        const string dogtagAssortId = "600000000000000000000005";
        const string childModAssortId = "600000000000000000000006";
        const string failStageAssortId = "600000000000000000000007";

        const string taskOne = "700000000000000000000001";
        const string taskTwo = "700000000000000000000002";
        const string taskThree = "700000000000000000000003";

        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
                {
                    ["started"] = new Dictionary<MongoId, MongoId>
                    {
                        [new MongoId(roublesAssortId)] = new MongoId(taskOne),
                    },
                    ["success"] = new Dictionary<MongoId, MongoId>
                    {
                        // Duplicate assortId across started + success must prefer "success".
                        [new MongoId(roublesAssortId)] = new MongoId(taskTwo),
                    },
                    ["fail"] = new Dictionary<MongoId, MongoId>
                    {
                        [new MongoId(failStageAssortId)] = new MongoId(taskThree),
                    },
                },
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(roublesAssortId),
                            Template = new MongoId(GunsmithBaseTpl),
                            ParentId = "hideout",
                            Upd = new Upd { BuyRestrictionMax = 3 },
                        },
                        // This attachment should point to the complete weapon offer.
                        new Item
                        {
                            Id = new MongoId(childModAssortId),
                            Template = new MongoId(GunsmithModTpl),
                            ParentId = roublesAssortId,
                        },
                        new Item
                        {
                            Id = new MongoId(failStageAssortId),
                            Template = new MongoId(TargetItemTpl),
                            ParentId = "",
                            Upd = new Upd { BuyRestrictionMax = 0 },
                        },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(roublesAssortId)] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 42000.1 }]],
                        [new MongoId(childModAssortId)] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 5000 }]],
                        [new MongoId(failStageAssortId)] = [[new BarterScheme { Template = new MongoId(BoltsTpl), Count = 1.5 }]],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int>
                    {
                        [new MongoId(roublesAssortId)] = 2,
                        // Loyalty level 0 must fall back to 1.
                        [new MongoId(failStageAssortId)] = 0,
                    },
                },
            },
            [new MongoId(PeacekeeperId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PeacekeeperId), Nickname = "Peacekeeper" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(dollarsAssortId),
                            Template = new MongoId(TargetItemTpl),
                            ParentId = null!,
                        },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(dollarsAssortId)] = [[new BarterScheme { Template = new MongoId(DollarsTpl), Count = 150 }]],
                    },
                    // Missing from LoyalLevelItems -> falls back to LL1.
                    LoyalLevelItems = [],
                },
            },
            [new MongoId(SkierId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(SkierId), Nickname = "Skier" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(eurosAssortId),
                            Template = new MongoId(TargetItemTpl),
                            ParentId = "hideout",
                        },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(eurosAssortId)] = [[new BarterScheme { Template = new MongoId(EurosTpl), Count = 200 }]],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int>
                    {
                        [new MongoId(eurosAssortId)] = 3,
                    },
                },
            },
            [new MongoId(RefId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(RefId), Nickname = "Ref" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId(gpCoinAssortId),
                            Template = new MongoId(TargetItemTpl),
                            ParentId = "hideout",
                        },
                        new Item
                        {
                            Id = new MongoId(dogtagAssortId),
                            Template = new MongoId(TargetItemTpl),
                            ParentId = "hideout",
                        },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(gpCoinAssortId)] = [[new BarterScheme { Template = new MongoId(GpCoinTpl), Count = 8 }]],
                        [new MongoId(dogtagAssortId)] =
                        [
                            [
                                new BarterScheme
                                {
                                    Template = new MongoId(DogtagBearTpl),
                                    Count = 4,
                                    Level = 20,
                                    Side = DogtagExchangeSide.Bear,
                                },
                                new BarterScheme
                                {
                                    Template = new MongoId(BoltsTpl),
                                    Count = 2,
                                },
                            ],
                        ],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int>
                    {
                        [new MongoId(gpCoinAssortId)] = 1,
                        [new MongoId(dogtagAssortId)] = 2,
                    },
                },
            },
        };

        var catalog = new SptTraderAssortOfferCatalog(
            traders,
            traderId => traderId switch
            {
                PraporId => "Prapor",
                PeacekeeperId => "Peacekeeper",
                SkierId => "Skier",
                RefId => "Ref",
                _ => traderId,
            },
            tpl => tpl switch
            {
                RoublesTpl => "Roubles",
                DollarsTpl => "Dollars",
                EurosTpl => "Euros",
                GpCoinTpl => "GP coin",
                DogtagBearTpl => "Dogtag BEAR",
                BoltsTpl => "Bolts",
                _ => tpl,
            });

        var allOffers = catalog.GetOffersByTemplateIds();
        var bundledOffer = Assert.Single(allOffers[GunsmithModTpl]);
        Assert.Equal(GunsmithBaseTpl, bundledOffer.BundleItemTpl);
        Assert.Equal(roublesAssortId, bundledOffer.AssortId);
        Assert.Equal(42001d, bundledOffer.RoubleEquivalent);

        var weaponOffers = allOffers[GunsmithBaseTpl];
        var weaponOffer = Assert.Single(weaponOffers);
        Assert.False(weaponOffer.IsBarter);
        Assert.Equal(2, weaponOffer.LoyaltyLevel);
        Assert.Equal(3, weaponOffer.BuyRestrictionMax);
        Assert.Equal(taskTwo, weaponOffer.RequiredTaskId);
        Assert.Equal("success", weaponOffer.RequiredTaskStage);
        Assert.Equal(42001, Assert.Single(weaponOffer.Costs).Count);
        Assert.True(weaponOffer.Costs[0].IsCurrency);

        var targetOffers = allOffers[TargetItemTpl];
        Assert.Equal(5, targetOffers.Count);

        // Order: USD cash LL1 (150) -> EUR cash LL3 (200) -> GP coin barter LL1 -> fail-stage barter LL1 -> Bear dogtag+bolts LL2.
        Assert.Equal(PeacekeeperId, targetOffers[0].TraderId);
        Assert.False(targetOffers[0].IsBarter);
        Assert.Equal(1, targetOffers[0].LoyaltyLevel);
        Assert.True(Assert.Single(targetOffers[0].Costs).IsCurrency);

        Assert.Equal(SkierId, targetOffers[1].TraderId);
        Assert.False(targetOffers[1].IsBarter);
        Assert.Equal(3, targetOffers[1].LoyaltyLevel);
        Assert.True(Assert.Single(targetOffers[1].Costs).IsCurrency);

        // GP coin is barter (IsCurrency = false, IsBarter = true), LL1, unlocked.
        Assert.Equal(RefId, targetOffers[2].TraderId);
        Assert.True(targetOffers[2].IsBarter);
        Assert.Equal(1, targetOffers[2].LoyaltyLevel);
        Assert.False(Assert.Single(targetOffers[2].Costs).IsCurrency);

        // Fail-stage task barter is LL1, task-locked (sorts after unlocked LL1 GP coin, before LL2 dogtag barter).
        Assert.Equal(PraporId, targetOffers[3].TraderId);
        Assert.True(targetOffers[3].IsBarter);
        Assert.Equal(1, targetOffers[3].LoyaltyLevel);
        Assert.Equal(taskThree, targetOffers[3].RequiredTaskId);
        Assert.Equal("fail", targetOffers[3].RequiredTaskStage);
        Assert.Null(targetOffers[3].BuyRestrictionMax);
        Assert.Equal(2, Assert.Single(targetOffers[3].Costs).Count);

        // Dogtag + bolts barter at LL2 preserves dogtag minLevel and side.
        var dogtagOffer = targetOffers[4];
        Assert.Equal(dogtagAssortId, dogtagOffer.AssortId);
        Assert.Equal(RefId, dogtagOffer.TraderId);
        Assert.True(dogtagOffer.IsBarter);
        Assert.Equal(2, dogtagOffer.LoyaltyLevel);
        Assert.Null(dogtagOffer.RequiredTaskId);
        Assert.Equal(2, dogtagOffer.Costs.Count);
        Assert.Equal(DogtagBearTpl, dogtagOffer.Costs[0].TemplateId);
        Assert.Equal(4, dogtagOffer.Costs[0].Count);
        Assert.False(dogtagOffer.Costs[0].IsCurrency);
        Assert.Equal(20, dogtagOffer.Costs[0].DogtagMinLevel);
        Assert.Equal("Bear", dogtagOffer.Costs[0].DogtagSide);
        Assert.Equal(BoltsTpl, dogtagOffer.Costs[1].TemplateId);
        Assert.Null(dogtagOffer.Costs[1].DogtagMinLevel);
        Assert.Null(dogtagOffer.Costs[1].DogtagSide);

        var filtered = catalog.GetOffersByTemplateIds(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { TargetItemTpl });
        Assert.Single(filtered);
        Assert.Equal(5, filtered[TargetItemTpl].Count);
    }

    [Fact]
    public void CatalogDeduplicatesSortsDeterministicallyAndCapsTopSixOffersPerTemplate()
    {
        var traders = new TradersTable();
        var items = new List<Item>();
        var schemes = new Dictionary<MongoId, List<List<BarterScheme>>>();
        var loyalties = new Dictionary<MongoId, int>();

        // Create 8 distinct offers plus 2 duplicate offers on Prapor & Therapist for TargetItemTpl.
        // Duplicate 1 & 2: identical TraderId + LL1 + no task + 50000 Roubles -> must collapse to 1.
        items.Add(new Item { Id = new MongoId("610000000000000000000001"), Template = new MongoId(TargetItemTpl), ParentId = "hideout" });
        items.Add(new Item { Id = new MongoId("610000000000000000000002"), Template = new MongoId(TargetItemTpl), ParentId = "hideout" });
        schemes[new MongoId("610000000000000000000001")] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 50000 }]];
        schemes[new MongoId("610000000000000000000002")] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 50000 }]];
        loyalties[new MongoId("610000000000000000000001")] = 1;
        loyalties[new MongoId("610000000000000000000002")] = 1;

        // Duplicate multi-cost barter with swapped cost order -> must collapse to 1.
        items.Add(new Item { Id = new MongoId("610000000000000000000003"), Template = new MongoId(TargetItemTpl), ParentId = "hideout" });
        items.Add(new Item { Id = new MongoId("610000000000000000000004"), Template = new MongoId(TargetItemTpl), ParentId = "hideout" });
        schemes[new MongoId("610000000000000000000003")] =
        [
            [
                new BarterScheme { Template = new MongoId(BoltsTpl), Count = 2 },
                new BarterScheme { Template = new MongoId(DogtagBearTpl), Count = 1, Level = 15, Side = DogtagExchangeSide.Bear },
            ],
        ];
        schemes[new MongoId("610000000000000000000004")] =
        [
            [
                new BarterScheme { Template = new MongoId(DogtagBearTpl), Count = 1, Level = 15, Side = DogtagExchangeSide.Bear },
                new BarterScheme { Template = new MongoId(BoltsTpl), Count = 2 },
            ],
        ];
        loyalties[new MongoId("610000000000000000000003")] = 1;
        loyalties[new MongoId("610000000000000000000004")] = 1;

        // Add 6 more distinct cash offers across LL1..LL4 and costs so total distinct offers = 8 (> cap 6).
        for (var i = 0; i < 6; i++)
        {
            var id = new MongoId($"61000000000000000000001{i}");
            items.Add(new Item { Id = id, Template = new MongoId(TargetItemTpl), ParentId = "hideout" });
            schemes[id] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 10000 + (i * 1000) }]];
            loyalties[id] = (i % 4) + 1;
        }

        traders[new MongoId(PraporId)] = new Trader
        {
            Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
            Dialogue = [],
            QuestAssort = [],
            Assort = new TraderAssort { Items = items, BarterScheme = schemes, LoyalLevelItems = loyalties },
        };

        // Therapist ties Prapor on LL1 cash cost 10000 -> "Prapor" sorts before "Therapist" by traderName.
        const string therapistTieId = "620000000000000000000001";
        traders[new MongoId(TherapistId)] = new Trader
        {
            Base = new TraderBase { Id = new MongoId(TherapistId), Nickname = "Therapist" },
            Dialogue = [],
            QuestAssort = [],
            Assort = new TraderAssort
            {
                Items = [new Item { Id = new MongoId(therapistTieId), Template = new MongoId(TargetItemTpl), ParentId = "hideout" }],
                BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                {
                    [new MongoId(therapistTieId)] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 10000 }]],
                },
                LoyalLevelItems = new Dictionary<MongoId, int> { [new MongoId(therapistTieId)] = 1 },
            },
        };

        var catalog = new SptTraderAssortOfferCatalog(
            traders,
            traderId => traderId == PraporId ? "Prapor" : "Therapist",
            tpl => tpl);

        var offers = catalog.GetOffersByTemplateIds()[TargetItemTpl];

        Assert.Equal(6, offers.Count);
        // LL1 cash offers: 10000 (Prapor before Therapist), 14000, 50000 (deduplicated!).
        Assert.Equal(PraporId, offers[0].TraderId);
        Assert.Equal(1, offers[0].LoyaltyLevel);
        Assert.Equal(10000, offers[0].Costs[0].Count);

        Assert.Equal(TherapistId, offers[1].TraderId);
        Assert.Equal(1, offers[1].LoyaltyLevel);
        Assert.Equal(10000, offers[1].Costs[0].Count);

        Assert.Equal(1, offers[2].LoyaltyLevel);
        Assert.Equal(14000, offers[2].Costs[0].Count);

        Assert.Equal(1, offers[3].LoyaltyLevel);
        Assert.Equal(50000, offers[3].Costs[0].Count);

        // Next: LL2 cash offers (11000, 15000), pushing LL3/LL4 and barter beyond cap 6.
        Assert.Equal(2, offers[4].LoyaltyLevel);
        Assert.Equal(11000, offers[4].Costs[0].Count);
        Assert.Equal(2, offers[5].LoyaltyLevel);
        Assert.Equal(15000, offers[5].Costs[0].Count);
    }

    [Fact]
    public void DogtagExchangePreservesMinLevelAndSideAndCachingRespectsLocaleAndInvalidate()
    {
        const string assortId = "630000000000000000000001";
        var traders = new TradersTable
        {
            [new MongoId(RefId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(RefId), Nickname = "Ref" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items = [new Item { Id = new MongoId(assortId), Template = new MongoId(TargetItemTpl), ParentId = "hideout" }],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(assortId)] =
                        [
                            [
                                new BarterScheme
                                {
                                    Template = new MongoId(DogtagBearTpl),
                                    Count = 3,
                                    Level = 25,
                                    Side = DogtagExchangeSide.Bear,
                                },
                            ],
                        ],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int> { [new MongoId(assortId)] = 2 },
                },
            },
        };

        var activeLocale = "en";
        var itemSuffix = "EN";
        var catalog = new SptTraderAssortOfferCatalog(
            traders,
            _ => "Ref",
            tpl => $"{tpl}-{itemSuffix}",
            localeCodeProvider: () => activeLocale);

        var first = Assert.Single(catalog.GetOffersByTemplateIds()[TargetItemTpl]);
        Assert.True(first.IsBarter);
        var dogtagCost = Assert.Single(first.Costs);
        Assert.Equal(25, dogtagCost.DogtagMinLevel);
        Assert.Equal("Bear", dogtagCost.DogtagSide);
        Assert.Equal($"{DogtagBearTpl}-EN", dogtagCost.Label);

        // Mutating assort without Invalidate or locale switch returns cached snapshot.
        traders[new MongoId(RefId)].Assort.LoyalLevelItems[new MongoId(assortId)] = 4;
        var cachedSameLocale = Assert.Single(catalog.GetOffersByTemplateIds()[TargetItemTpl]);
        Assert.Equal(2, cachedSameLocale.LoyaltyLevel);

        // Invalidate forces rebuild in the same locale.
        catalog.Invalidate();
        var afterInvalidate = Assert.Single(catalog.GetOffersByTemplateIds()[TargetItemTpl]);
        Assert.Equal(4, afterInvalidate.LoyaltyLevel);

        // Switching ActiveLocaleCode automatically rebuilds snapshot for the new locale.
        activeLocale = "fr";
        itemSuffix = "FR";
        var afterLocaleSwitch = Assert.Single(catalog.GetOffersByTemplateIds()[TargetItemTpl]);
        Assert.Equal($"{DogtagBearTpl}-FR", Assert.Single(afterLocaleSwitch.Costs).Label);

        // Filter edge cases: empty set returns empty dictionary.
        Assert.Empty(catalog.GetOffersByTemplateIds(new HashSet<string>()));
    }

    [Fact]
    public void StockRevisionRefreshesProjectedOffers()
    {
        var (locale, names, traders) = CreateLocalizationAndTraderContext();
        var catalog = new SptTraderAssortOfferCatalog(TestLoggerFactory.Create<NyxRaidCompanionMod>(), new TraderLocaleResolver(locale), names, traders);
        var tree = BuildSampleTree();
        int Loyalty() => JsonSerializer.SerializeToElement(RaidBoardUiMetadataHelper.BuildMetaPayload(
            "stock-test", tree, new("Ready", null, null, null), new MapLocaleResolver(locale),
            new TraderLocaleResolver(locale), new TraderAvatarResolver(traders, new ImageRouterService(), new FileUtil()),
            names, traderAssortOffers: catalog), RaidBoardEndpointUtilities.JsonOptions)
            .GetProperty("traderOffers").GetProperty(TargetItemTpl)[0].GetProperty("loyaltyLevel").GetInt32();

        Assert.Equal(1, Loyalty());
        var revision = catalog.StockRevision;
        var assort = traders[new MongoId(PraporId)].Assort;
        assort.LoyalLevelItems[assort.Items[0].Id] = 4;
        assort.NextResupply = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        Assert.Equal(4, Loyalty());
        Assert.NotEqual(revision, catalog.StockRevision);
    }

    [Fact]
    public async Task MetaPayloadAndEndpointsIncludeTrackedTraderOffersAndInvalidateOnRebuildAndLocaleChange()
    {
        var (localeCatalog, displayNameResolver, tradersTable) = CreateLocalizationAndTraderContext();
        var offerCatalog = new SptTraderAssortOfferCatalog(
            TestLoggerFactory.Create<NyxRaidCompanionMod>(),
            new TraderLocaleResolver(localeCatalog),
            displayNameResolver,
            tradersTable);

        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var stage = (Stage)RuntimeHelpers.GetUninitializedObject(typeof(Stage));
        stage.Requirements =
        [
            new StageRequirement
            {
                Type = "Item",
                TemplateId = new MongoId(HideoutUpgradeItemTpl),
                Count = 2,
            },
        ];

        var area = (HideoutArea)RuntimeHelpers.GetUninitializedObject(typeof(HideoutArea));
        area.Id = new MongoId("640000000000000000000001");
        area.Type = HideoutAreas.Workbench;
        area.Stages = new Dictionary<string, Stage> { ["1"] = stage };

        var recipe = (HideoutProduction)RuntimeHelpers.GetUninitializedObject(typeof(HideoutProduction));
        recipe.Id = new MongoId("640000000000000000000002");
        recipe.AreaType = HideoutAreas.Workbench;
        recipe.EndProduct = new MongoId(CraftEndProductTpl);
        recipe.Count = 1;
        recipe.ProductionTime = 600;
        recipe.Requirements =
        [
            new Requirement { Type = "Item", TemplateId = new MongoId(CraftIngredientTpl), Count = 1 },
            new Requirement { Type = "Tool", TemplateId = new MongoId(CraftToolTpl) },
        ];

        var hideoutTable = new HideoutTable
        {
            Areas = [area],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData
            {
                Recipes = [recipe],
                ScavRecipes = [],
                CultistRecipes = [],
            },
            Settings = null!,
            Qte = [],
        };
        var hideoutCatalog = new HideoutCatalogFileService(hideoutTable, jsonUtil);
        var productionCatalog = new HideoutProductionCatalogFileService(hideoutTable, jsonUtil);

        var tree = BuildSampleTree();
        var indexState = new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null);

        // When traderAssortOffers is null, traderOffers is an empty dictionary.
        var nullOfferJson = JsonSerializer.Serialize(
            RaidBoardUiMetadataHelper.BuildMetaPayload(
                "0.1.0",
                tree,
                indexState,
                new MapLocaleResolver(localeCatalog),
                new TraderLocaleResolver(localeCatalog),
                new TraderAvatarResolver(tradersTable, new ImageRouterService(), new FileUtil()),
                displayNameResolver),
            RaidBoardEndpointUtilities.JsonOptions);
        using (var nullDoc = JsonDocument.Parse(nullOfferJson))
        {
            var traderOffersEl = nullDoc.RootElement.GetProperty("traderOffers");
            Assert.Equal(JsonValueKind.Object, traderOffersEl.ValueKind);
            Assert.Empty(traderOffersEl.EnumerateObject());
        }

        // With live catalogs wired, all task + gunsmith + reward + starting + hideout + craft TPLs are included,
        // and untracked assort TPLs are excluded.
        var populatedJson = JsonSerializer.Serialize(
            RaidBoardUiMetadataHelper.BuildMetaPayload(
                "0.1.0",
                tree,
                indexState,
                new MapLocaleResolver(localeCatalog),
                new TraderLocaleResolver(localeCatalog),
                new TraderAvatarResolver(tradersTable, new ImageRouterService(), new FileUtil()),
                displayNameResolver,
                traderAssortOffers: offerCatalog,
                hideoutCatalog: hideoutCatalog,
                productionCatalog: productionCatalog),
            RaidBoardEndpointUtilities.JsonOptions);

        using (var doc = JsonDocument.Parse(populatedJson))
        {
            var offersObj = doc.RootElement.GetProperty("traderOffers");
            Assert.True(offersObj.TryGetProperty(TargetItemTpl, out var targetOffers));
            Assert.Equal(1, targetOffers.GetArrayLength());
            Assert.True(offersObj.TryGetProperty(GunsmithBaseTpl, out _));
            Assert.True(offersObj.TryGetProperty(GunsmithModTpl, out _));
            Assert.True(offersObj.TryGetProperty(RewardItemTpl, out _));
            Assert.True(offersObj.TryGetProperty(StartingItemTpl, out _));
            Assert.True(offersObj.TryGetProperty(HideoutUpgradeItemTpl, out _));
            Assert.True(offersObj.TryGetProperty(CraftEndProductTpl, out _));
            Assert.True(offersObj.TryGetProperty(CraftIngredientTpl, out _));
            Assert.True(offersObj.TryGetProperty(CraftToolTpl, out _));
            Assert.False(offersObj.TryGetProperty(UnrelatedAssortTpl, out _));
        }

        // Mutate trader assort, then verify HandleManualRebuildAsync invalidates SptTraderAssortOfferCatalog.
        var firstOfferId = tradersTable[new MongoId(PraporId)].Assort.Items[0].Id;
        tradersTable[new MongoId(PraporId)].Assort.LoyalLevelItems[firstOfferId] = 4;

        // Prime cache before invalidation.
        Assert.Equal(1, offerCatalog.GetOffersByTemplateIds()[TargetItemTpl][0].LoyaltyLevel);

        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var runtimeState = new TaskIndexRuntimeState();
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var taskIndexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        var services = new ServiceCollection();
        services.AddSingleton(offerCatalog);
        services.AddSingleton(hideoutCatalog);
        services.AddSingleton(productionCatalog);
        services.AddSingleton(taskIndexProvider);
        using var provider = services.BuildServiceProvider();

        try
        {
            var rebuildContext = new DefaultHttpContext { RequestServices = provider };
            rebuildContext.Response.Body = new MemoryStream();
            await RaidBoardAdminEndpoints.HandleManualRebuildAsync(rebuildContext, logger);

            Assert.Equal(StatusCodes.Status202Accepted, rebuildContext.Response.StatusCode);
            Assert.Equal(4, offerCatalog.GetOffersByTemplateIds()[TargetItemTpl][0].LoyaltyLevel);
        }
        finally
        {
            await taskIndexProvider.CurrentBackgroundWork;
        }
    }

    private static TaskTreeIndexResponseDto BuildSampleTree()
    {
        var weaponAssembly = new TaskWeaponAssemblyRequirementDto(
            TargetItemTpls: [GunsmithBaseTpl],
            ContainsItemTpls: [GunsmithModTpl],
            RequiredCategoryIds: [],
            Durability: null,
            Ergonomics: null,
            Recoil: null,
            MagazineCapacity: null,
            Weight: null,
            Width: null,
            Height: null,
            BaseAccuracy: null,
            EffectiveDistance: null,
            MuzzleVelocity: null,
            EmptyTacticalSlot: null);

        var objectiveNode = new TaskConditionNodeDto(
            ObjectiveId: "q1:c1",
            ConditionId: "c1",
            RootConditionId: "c1",
            TaskId: "q1",
            Map: null,
            TaskType: "PickUp",
            TargetTaskId: null,
            ConditionText: "Hand over item",
            RequiredCount: 1,
            RequiredItems:
            [
                new TaskItemRequirementDto(
                    TargetItemTpls: [TargetItemTpl],
                    TargetItemLabels: ["Target Item"],
                    Quantity: 1,
                    FoundInRaid: false,
                    TargetMatch: "all"),
            ],
            CompletionState: "Active",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: [],
            WeaponAssembly: weaponAssembly);

        var branch = new TaskBranchDto(
            TaskId: "q1",
            TaskName: "Sample Task",
            Title: "Sample Task",
            TraderId: PraporId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteTaskIds: [],
            StartRequirements: [],
            Rewards: [new TaskRewardDto("Item", "Reward Item", 1, RewardItemTpl)],
            StartingItems: [new TaskRewardDto("Item", "Starting Item", 1, StartingItemTpl)],
            FailRewards: [],
            CompletionState: "Available",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderTasks: [],
            Objectives: [objectiveNode],
            FailConditions: [],
            FailRules: []);

        return new TaskTreeIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "idx-offers",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskTreeIndexStatsDto(1, 1, 1, 0),
            Traders: [new TaskTreeTraderDto(PraporId, "Prapor", [branch])]);
    }

    private static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames, TradersTable Traders) CreateLocalizationAndTraderContext()
    {
        var trackedTpls = new[]
        {
            TargetItemTpl,
            GunsmithBaseTpl,
            GunsmithModTpl,
            RewardItemTpl,
            StartingItemTpl,
            HideoutUpgradeItemTpl,
            CraftEndProductTpl,
            CraftIngredientTpl,
            CraftToolTpl,
            UnrelatedAssortTpl,
        };

        var items = new List<Item>(trackedTpls.Length);
        var barterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>();
        var loyalLevels = new Dictionary<MongoId, int>();

        for (var i = 0; i < trackedTpls.Length; i++)
        {
            var assortId = new MongoId($"6500000000000000000000{i:x2}");
            items.Add(new Item
            {
                Id = assortId,
                Template = new MongoId(trackedTpls[i]),
                ParentId = "hideout",
            });
            barterScheme[assortId] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 1000 + (i * 100) }]];
            loyalLevels[assortId] = 1;
        }

        var tradersTable = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items = items,
                    BarterScheme = barterScheme,
                    LoyalLevelItems = loyalLevels,
                },
            },
        };

        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();
        var dict = new GlobalLocaleDictionary
        {
            [$"{RoublesTpl} Name"] = "Roubles",
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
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
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(tradersTable)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNames, tradersTable);
    }

    [Fact]
    public async Task HandleLocalePostInvalidatesTraderOfferCatalogAndUpdatesLocalizedLabels()
    {
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nrc-offer-locale-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var runtimeState = new TaskIndexRuntimeState();
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var taskIndexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        try
        {
            var enDict = new GlobalLocaleDictionary
            {
                [$"{RoublesTpl} Name"] = "Roubles",
                [$"{PraporId} Nickname"] = "Prapor",
            };
            var ruDict = new GlobalLocaleDictionary
            {
                [$"{RoublesTpl} Name"] = "Рубли",
                [$"{PraporId} Nickname"] = "Прапор",
            };
            var localeTable = new LocaleTable
            {
                Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => enDict, cacheValue: true),
                    ["ru"] = new LazyLoad<GlobalLocaleDictionary>(() => ruDict, cacheValue: true),
                },
                Menu = [],
                Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["en"] = "English",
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
                    ServerSupportedLocales = ["en", "ru"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                });
            var discovery = new SptGlobalLocaleDiscovery(localeTable);
            var settingsStore = new LocaleSettingsStore(
                logger,
                discovery,
                () => "en",
                IOPath.Combine(tempDirectory, "locale.json"));
            var localeCatalog = new SptLocaleCatalog(logger, localeService, settingsStore);

            const string assortId = "660000000000000000000001";
            var tradersTable = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader
                {
                    Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                    Dialogue = [],
                    QuestAssort = [],
                    Assort = new TraderAssort
                    {
                        Items = [new Item { Id = new MongoId(assortId), Template = new MongoId(TargetItemTpl), ParentId = "hideout" }],
                        BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                        {
                            [new MongoId(assortId)] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 5000 }]],
                        },
                        LoyalLevelItems = new Dictionary<MongoId, int> { [new MongoId(assortId)] = 1 },
                    },
                },
            };

            var templatesTable = CreateEmptyTemplateTable();
            var itemTemplates = new SptItemTemplateCatalog(templatesTable);
            var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
            var taskLocale = new TaskLocaleTextResolver(localeCatalog);
            var displayNameResolver = new SptDisplayNameResolver(
                localeCatalog,
                taskLocale,
                new ItemDisplayNameResolver(localeCatalog, itemTemplates),
                new TraderDisplayNameResolver(new SptTraderCatalog(tradersTable)),
                new CustomizationDisplayNameResolver(localeCatalog, fallback),
                new AchievementDisplayNameResolver(localeCatalog, fallback));

            var phraseCatalog = new ServerPhraseCatalog(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var offerCatalog = new SptTraderAssortOfferCatalog(
                logger,
                traderLocale,
                displayNameResolver,
                tradersTable,
                phraseCatalog);

            var initialOffer = Assert.Single(offerCatalog.GetOffersByTemplateIds()[TargetItemTpl]);
            Assert.Equal("Prapor", initialOffer.TraderName);
            Assert.Equal("Roubles", initialOffer.Costs[0].Label);

            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
                Settings = null!,
                Qte = [],
            };

            var services = new ServiceCollection();
            services.AddSingleton(settingsStore);
            services.AddSingleton(discovery);
            services.AddSingleton(localeCatalog);
            services.AddSingleton(new TraderTaskAssortUnlockIndex(logger, traderLocale, displayNameResolver, tradersTable, templatesTable, phraseCatalog));
            services.AddSingleton(new TraderTaskServiceUnlockIndex(logger, new TraderServiceCatalog(tradersTable), new TraderServiceRewardLabelResolver(phraseCatalog), traderLocale, displayNameResolver, phraseCatalog));
            services.AddSingleton(new HideoutTaskProductionUnlockIndex(logger, new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])), new HideoutLocaleResolver(localeCatalog), displayNameResolver));
            services.AddSingleton(new RaidBoardSnapshotCache());
            services.AddSingleton(taskIndexProvider);
            services.AddSingleton(offerCatalog);
            using var provider = services.BuildServiceProvider();

            var bytes = Encoding.UTF8.GetBytes("""{"localeCode":"ru"}""");
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.Method = HttpMethods.Post;
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
            context.Response.Body = new MemoryStream();

            await RaidBoardSettingsEndpoints.HandleLocalePostAsync(context, logger);
            await taskIndexProvider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);

            var localizedOffer = Assert.Single(offerCatalog.GetOffersByTemplateIds()[TargetItemTpl]);
            Assert.Equal("Прапор", localizedOffer.TraderName);
            Assert.Equal("Рубли", localizedOffer.Costs[0].Label);
        }
        finally
        {
            await taskIndexProvider.CurrentBackgroundWork;
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static TemplateTable CreateEmptyTemplateTable()
    {
        var table = (TemplateTable)RuntimeHelpers.GetUninitializedObject(typeof(TemplateTable));
        typeof(TemplateTable).GetProperty(nameof(TemplateTable.Items))!.SetValue(
            table,
            new Dictionary<MongoId, TemplateItem>());
        return table;
    }
}
