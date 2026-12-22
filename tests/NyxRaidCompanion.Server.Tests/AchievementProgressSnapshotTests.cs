using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class AchievementProgressSnapshotTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string ItemTplA = "54527ac44bdc2d36668b4567";
    private const string CustomizationId = "64ef3fa81a5f313cb144bf89";

    [Fact]
    public void TraderUnlockRewardHandlerPopulatesTargetTraderId()
    {
        var (_, displayNames, localeCatalog) = CreateLocalizationStack(CreateTradersTable());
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
        var (_, displayNames, localeCatalog) = CreateLocalizationStack(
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
        var (_, displayNames, localeCatalog) = CreateLocalizationStack(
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

    [Theory]
    [InlineData("Rare", 1)]
    [InlineData("Seasonal", 0)]
    public void LiveAchievementConditionsTrackProfileChangesAndFactionSummary(string rarity, int rareTotal)
    {
        const string liveId = "aaaa11111111111111111171";
        const string opposingId = "aaaa11111111111111111172";
        const string taskId = "aaaa11111111111111111173";
        var templates = CreateEmptyTemplateTable();
        templates.Achievements.Add(new Achievement
        {
            AssetPath = default!,
            InstantComplete = default!,
            ShowNotificationsInGame = default!,
            prefab = default!,
            Id = new MongoId(liveId),
            Index = 1,
            ImageUrl = string.Empty,
            Rewards = [],
            Hidden = false,
            ShowConditions = true,
            ProgressBarEnabled = true,
            Rarity = rarity,
            Side = "USEC",
            ShowProgress = true,
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    MakeCondition(1, "Quest", taskId, null) with { Status = [QuestStatusEnum.Success] },
                    MakeCondition(2, "Level", null, 20),
                    MakeCondition(3, "Skill", "Endurance", 4),
                    MakeCondition(4, "TraderLoyalty", PraporId, 3),
                    MakeCondition(5, "HideoutArea", "10", 2),
                    MakeCondition(6, "Block", null, null),
                ],
            },
        });
        templates.Achievements.Add(new Achievement
        {
            AssetPath = default!,
            InstantComplete = default!,
            ShowNotificationsInGame = default!,
            ShowProgress = default!,
            prefab = default!,
            Id = new MongoId(opposingId),
            Index = 2,
            ImageUrl = string.Empty,
            Rewards = [],
            Conditions = new AchievementQuestConditionTypes { AvailableForFinish = [] },
            Hidden = false,
            ShowConditions = false,
            ProgressBarEnabled = false,
            Rarity = "Legendary",
            Side = "Bear",
        });

        var pmc = new PmcData
        {
            Info = new SptInfo { Side = "Usec", Level = 10 },
            Quests =
            [
                new SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus
                {
                    QId = new MongoId(taskId),
                    Status = QuestStatusEnum.Success,
                    StartTime = 0,
                    StatusTimers = [],
                },
            ],
            Skills = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Skills
            {
                Common = [new CommonSkill { Id = SkillTypes.Endurance, Progress = 250 }],
            },
            TradersInfo = new Dictionary<MongoId, TraderInfo> { [new MongoId(PraporId)] = new TraderInfo { LoyaltyLevel = 2, Standing = 0.4 } },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas = [new BotHideoutArea { Type = SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas.Workbench, Level = 1 }],
            },
        };
        var (locales, names, _) = CreateLocalizationStack(CreateTradersTable());
        var catalog = new SptAchievementCatalog(templates, CreateJsonUtil(), names, CreateRewardExtractor(names, locales), new MapLocaleResolver(locales));
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var profiles = new Dictionary<MongoId, SptProfile>
        {
            [new MongoId(ProfileAId)] = new SptProfile { CharacterData = new Characters { PmcData = pmc } },
        };
        var selection = new ProfileSelectionService(() => profiles, new ActiveProfileTracker(null!), new SelectedProfileStore(logger, null));
        var cache = new RaidBoardSnapshotCache();
        var provider = new ProfileAchievementProgressSnapshotProvider(new SelectedPmcProfileResolver(selection), catalog,
            new AchievementIconResolver(catalog, new ImageRouterService(), new FileUtil(), null), names, cache);

        var snapshot = provider.Build(ProfileAId);
        Assert.Equal(1, snapshot.Summary.Total);
        Assert.Equal(rareTotal, snapshot.Summary.RareTotal);
        Assert.Equal(0, snapshot.Summary.LegendaryTotal);
        Assert.Equal(2, snapshot.Achievements.Count);
        var live = Assert.Single(snapshot.Achievements, entry => entry.AchievementId == liveId);
        Assert.Equal(rarity, live.Rarity);
        Assert.True(live.IsUnobtainable);
        Assert.True(live.ShowProgress);
        Assert.Equal([1d, 10d, 2.5d, 2d, 1d, 0d], live.Conditions.Select(static condition => condition.Current));

        var liveProfile = new SelectedPmcProfileResult((ProfileAId, pmc));
        var liveState = new PmcLiveConditionState(liveProfile, PmcProfileReader.ExtractTraderInfos(pmc), new Dictionary<string, NyxRaidCompanion.Core.Models.TaskStatus>());
        Assert.Equal(0.4, liveState.Evaluate("TraderStanding", new TaskLiveConditionDto(PraporId, 0.5, ">="))?.Current);

        pmc.TradersInfo[new MongoId(PraporId)] = new TraderInfo { LoyaltyLevel = 3 };
        cache.Clear();
        var updated = provider.Build(ProfileAId);
        Assert.NotEqual(snapshot.AchievementsVersion, updated.AchievementsVersion);
        Assert.True(Assert.Single(updated.Achievements, entry => entry.AchievementId == liveId).Conditions[3].IsComplete);

        static QuestCondition MakeCondition(int number, string type, string? target, double? value) => new()
        {
            Id = new MongoId($"cccc{number:D20}"),
            DynamicLocale = false,
            ConditionType = type,
            Target = target is null ? null : new ListOrT<string>(null!, target),
            Value = value,
        };
    }

    [Fact]
    public void AchievementDisplayNameAndDescriptionResolveActiveLocaleAndFallback()
    {
        const string achId = "aaaa00000000000000000001";
        const string fallbackOnlyId = "aaaa00000000000000000002";
        const string missingId = "aaaa00000000000000000003";

        var tempDir = CreateTempDirectory("nrc-ach-locale");
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var localeSettings = new LocaleSettingsStore(
                logger,
                discovery: null,
                desiredLocaleProvider: null,
                filePath: IOPath.Combine(tempDir, "locale.json"));
            localeSettings.Save(new LocaleSettingsStore.LocaleSettingsDto("fr"));

            var locales = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{achId} name"] = "English Title",
                    [$"{achId} description"] = "English Description",
                    [$"{fallbackOnlyId} Name"] = "Fallback Title",
                    [$"{fallbackOnlyId} Description"] = "Fallback Description",
                },
                ["fr"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{achId} name"] = "Titre Francais",
                    [$"{achId} description"] = "Description Francaise",
                },
            };

            var (_, displayNames, _) = CreateLocalizationStack(CreateTradersTable(), locales, localeSettings);

            Assert.Equal("Titre Francais", displayNames.AchievementNameOrId(achId));
            Assert.Equal("Description Francaise", displayNames.AchievementDescriptionOrEmpty(achId));
            Assert.Equal("Fallback Title", displayNames.AchievementNameOrId(fallbackOnlyId));
            Assert.Equal("Fallback Description", displayNames.AchievementDescriptionOrEmpty(fallbackOnlyId));
            Assert.Equal(missingId, displayNames.AchievementNameOrId(missingId));
            Assert.Equal(string.Empty, displayNames.AchievementDescriptionOrEmpty(missingId));
            Assert.Equal(string.Empty, displayNames.AchievementDescriptionOrEmpty("   "));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    public void CatalogParsesOfficialAndCustomAchievementsConditionsMapsRewardsAndCachesByVersion()
    {
        const string officialId = "aaaa11111111111111111111";
        const string customId = "bbbb22222222222222222222";
        const string blockId = "cccc33333333333333333333";

        const string condKillsId = "dddd11111111111111111111";
        const string condExitId = "dddd22222222222222222222";
        const string condVisitId = "dddd33333333333333333333";
        const string condBlockId = "dddd44444444444444444444";

        var templates = CreateEmptyTemplateTable();
        templates.Achievements.Add(new Achievement
        {
            Id = new MongoId(officialId),
            Index = 200,
            ImageUrl = "/files/achievement/Rare_29.png",
            AssetPath = string.Empty,
            InstantComplete = false,
            ShowNotificationsInGame = false,
            prefab = string.Empty,
            Rarity = "Rare",
            Side = "Pmc",
            Hidden = false,
            ShowConditions = true,
            ShowProgress = true,
            ProgressBarEnabled = true,
            Rewards =
            [
                new Reward
                {
                    Id = new MongoId("eeee11111111111111111111"),
                    Type = RewardType.AssortmentUnlock,
                    TraderId = new StringOrInt(PraporId),
                    LoyaltyLevel = 2,
                    Items = [new Item { Id = new MongoId("ffff11111111111111111111"), Template = new MongoId(ItemTplA) }],
                },
                new Reward
                {
                    Id = new MongoId("eeee22222222222222222222"),
                    Type = RewardType.CustomizationDirect,
                    Target = CustomizationId,
                },
            ],
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    new QuestCondition
                    {
                        Id = new MongoId(condKillsId),
                        DynamicLocale = false,
                        ConditionType = "CounterCreator",
                        Value = 15d,
                        Counter = new QuestConditionCounter
                        {
                            Id = "c1",
                            Conditions =
                            [
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110001"),
                                    ConditionType = "Kills",
                                    Target = new ListOrT<string>(null!, "Savage"),
                                    SavageRole = ["bossZryachiy"],
                                },
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110002"),
                                    ConditionType = "Location",
                                    Target = new ListOrT<string>(["factory4_night", "factory4_day"], null!),
                                },
                            ],
                        },
                    },
                    new QuestCondition
                    {
                        Id = new MongoId(condExitId),
                        DynamicLocale = false,
                        ConditionType = "CounterCreator",
                        Value = 3d,
                        Counter = new QuestConditionCounter
                        {
                            Id = "c2",
                            Conditions =
                            [
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110003"),
                                    ConditionType = "ExitStatus",
                                    Status = ["Survived"],
                                },
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110004"),
                                    ConditionType = "Location",
                                    Target = new ListOrT<string>(["Sandbox", "Sandbox_high"], null!),
                                },
                            ],
                        },
                    },
                ],
            },
        });

        templates.CustomAchievements.Add(new Achievement
        {
            Id = new MongoId(customId),
            Index = 100,
            ImageUrl = "/files/achievement/CustomIcon.png",
            AssetPath = string.Empty,
            InstantComplete = false,
            ShowNotificationsInGame = false,
            prefab = string.Empty,
            Rarity = "Legendary",
            Side = "All",
            Hidden = true,
            ShowConditions = true,
            ShowProgress = false,
            ProgressBarEnabled = false,
            Rewards =
            [
                new Reward
                {
                    Id = new MongoId("eeee33333333333333333333"),
                    Type = RewardType.Item,
                    Items =
                    [
                        new Item
                        {
                            Id = new MongoId("ffff22222222222222222222"),
                            Template = new MongoId(ItemTplA),
                            Upd = new Upd { StackObjectsCount = 5 },
                        },
                    ],
                },
            ],
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    new QuestCondition
                    {
                        Id = new MongoId(condVisitId),
                        DynamicLocale = false,
                        ConditionType = "CounterCreator",
                        Value = 0d, // <= 0 defaults to 1
                        Counter = new QuestConditionCounter
                        {
                            Id = "c3",
                            Conditions =
                            [
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110005"),
                                    ConditionType = "VisitPlace",
                                    Target = new ListOrT<string>(null!, "achiv_office"),
                                },
                                new QuestConditionCounterCondition
                                {
                                    Id = new MongoId("111111111111111111110006"),
                                    ConditionType = "Location",
                                    Target = new ListOrT<string>(["any", "bigmap"], null!),
                                },
                            ],
                        },
                    },
                ],
            },
        });

        templates.Achievements.Add(new Achievement
        {
            Id = new MongoId(blockId),
            Index = 300,
            ImageUrl = string.Empty,
            AssetPath = string.Empty,
            InstantComplete = false,
            ShowNotificationsInGame = false,
            ShowProgress = false,
            prefab = string.Empty,
            Rarity = "Common",
            Side = "All",
            Hidden = false,
            ShowConditions = false,
            ProgressBarEnabled = false,
            Rewards = [],
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    new QuestCondition
                    {
                        Id = new MongoId(condBlockId),
                        DynamicLocale = false,
                        ConditionType = "Block",
                    },
                ],
            },
        });

        var locales = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = new(StringComparer.OrdinalIgnoreCase)
            {
                [$"{officialId} name"] = "Zryachiy Hunter",
                [$"{officialId} description"] = "Defeat Zryachiy.",
                [$"{customId} name"] = "Secret Visitor",
                [$"{customId} description"] = "Visit the secret office.",
                [$"{condVisitId} description"] = "Localized visit objective",
                [$"{ItemTplA} Name"] = "M855A1",
                [$"{CustomizationId} Name"] = "USEC Predator",
                ["factory4_day"] = "Factory",
                ["Sandbox"] = "Ground Zero",
            },
        };

        var tempDir = CreateTempDirectory("nrc-ach-catalog");
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var localeSettings = new LocaleSettingsStore(
                logger,
                discovery: null,
                desiredLocaleProvider: null,
                filePath: IOPath.Combine(tempDir, "locale.json"));

            locales["fr"] = new(StringComparer.OrdinalIgnoreCase)
            {
                [$"{officialId} name"] = "Chasseur de Zryachiy",
            };

            var (localeCatalog, displayNames, _) = CreateLocalizationStack(CreateTradersTable(), locales, localeSettings);
            var catalog = new SptAchievementCatalog(
                templates,
                CreateJsonUtil(),
                displayNames,
                CreateRewardExtractor(displayNames, localeCatalog),
                new MapLocaleResolver(localeCatalog));

            var first = catalog.LoadAll(out var v1);
            var unchanged = catalog.LoadAll(out var v1Again);

            Assert.Same(first, unchanged);
            Assert.Equal(v1, v1Again);
            Assert.Equal(3, first.Count);

            // Sorted by Index: custom (100), official (200), block (300)
            var custom = first[0];
            Assert.True(custom.IsCustom);
            Assert.Equal("Secret Visitor", custom.Name);
            Assert.Equal("Visit the secret office.", custom.Description);
            var customCond = Assert.Single(custom.Conditions);
            Assert.Equal(1d, customCond.Target);
            Assert.Equal("Localized visit objective", customCond.Text);
            Assert.Null(customCond.MapId);
            Assert.Null(customCond.MapName);
            Assert.Equal("Item", Assert.Single(custom.Rewards).Type);

            var official = first[1];
            Assert.False(official.IsCustom);
            Assert.Equal("Zryachiy Hunter", official.Name);
            Assert.Equal("Defeat Zryachiy.", official.Description);
            Assert.Equal(2, official.Conditions.Count);

            var killCond = official.Conditions[0];
            Assert.Equal("CounterCreator", killCond.ConditionType);
            Assert.Equal(15d, killCond.Target);
            Assert.Equal("factory4_day", killCond.MapId);
            Assert.Equal("Factory", killCond.MapName);
            Assert.Contains("Zryachiy", killCond.Text, StringComparison.Ordinal);
            Assert.Contains("Factory", killCond.Text, StringComparison.Ordinal);

            var exitCond = official.Conditions[1];
            Assert.Equal("sandbox", exitCond.MapId);
            Assert.Equal("Ground Zero", exitCond.MapName);
            Assert.Contains("Survive", exitCond.Text, StringComparison.Ordinal);
            Assert.Contains("Ground Zero", exitCond.Text, StringComparison.Ordinal);

            Assert.Equal(2, official.Rewards.Count);
            Assert.Equal("AssortmentUnlock", official.Rewards[0].Type);
            Assert.Equal("CustomizationDirect", official.Rewards[1].Type);

            var blockEntry = first[2];
            var blockCond = Assert.Single(blockEntry.Conditions);
            Assert.Equal("Block", blockCond.ConditionType);
            Assert.Equal(1d, blockCond.Target);
            Assert.Equal("Block", blockCond.Text);

            // Locale change updates catalog version and resolved text.
            localeSettings.Save(new LocaleSettingsStore.LocaleSettingsDto("fr"));
            var afterLocale = catalog.LoadAll(out var v2);
            Assert.NotEqual(v1, v2);
            Assert.Equal("Chasseur de Zryachiy", afterLocale[1].Name);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    public async Task AchievementCatalogSkipsReparseOnCacheHitsAndRefreshesAfterInvalidateAndLocalePost()
    {
        const string achId = "aaaa11111111111111111121";
        var achievement = new Achievement
        {
            Id = new MongoId(achId),
            Index = 1,
            ImageUrl = string.Empty,
            AssetPath = string.Empty,
            InstantComplete = false,
            ShowNotificationsInGame = false,
            ShowProgress = false,
            prefab = string.Empty,
            Rarity = "Common",
            Side = "All",
            Hidden = false,
            ShowConditions = true,
            ProgressBarEnabled = true,
            Rewards = [],
            Conditions = new AchievementQuestConditionTypes { AvailableForFinish = [] },
        };
        var templates = CreateEmptyTemplateTable();
        templates.Achievements.Add(achievement);

        var tempDir = CreateTempDirectory("nrc-ach-cache");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var runtimeState = new TaskIndexRuntimeState();
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var taskIndexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        try
        {
            var enDict = new GlobalLocaleDictionary { [$"{achId} name"] = "Original Title" };
            var frDict = new GlobalLocaleDictionary { [$"{achId} name"] = "Titre Initial" };
            var localeTable = new LocaleTable
            {
                Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => enDict, cacheValue: true),
                    ["fr"] = new LazyLoad<GlobalLocaleDictionary>(() => frDict, cacheValue: true),
                },
                Menu = [],
                Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["en"] = "English",
                    ["fr"] = "Français",
                },
            };
            var localeService = new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en", "fr"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                });
            var discovery = new SptGlobalLocaleDiscovery(localeTable);
            var localeSettings = new LocaleSettingsStore(
                logger,
                discovery,
                desiredLocaleProvider: null,
                filePath: IOPath.Combine(tempDir, "locale.json"));
            var localeCatalog = new SptLocaleCatalog(logger, localeService, localeSettings);
            var itemCatalog = new SptItemTemplateCatalog(templates);
            var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
            var taskLocale = new TaskLocaleTextResolver(localeCatalog);
            var traders = CreateTradersTable();
            var displayNames = new SptDisplayNameResolver(
                localeCatalog,
                taskLocale,
                new ItemDisplayNameResolver(localeCatalog, itemCatalog),
                new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
                new CustomizationDisplayNameResolver(localeCatalog, fallback),
                new AchievementDisplayNameResolver(localeCatalog, fallback));
            var catalog = new SptAchievementCatalog(
                templates,
                CreateJsonUtil(),
                displayNames,
                CreateRewardExtractor(displayNames, localeCatalog),
                new MapLocaleResolver(localeCatalog));

            var first = catalog.LoadAll(out var v1);
            Assert.Equal("Common", Assert.Single(first).Rarity);
            Assert.Equal("Original Title", first[0].Name);

            // In-place property mutation is not re-parsed until Invalidate() is called.
            achievement.Rarity = "Rare";
            var cachedHit = catalog.LoadAll(out var v1Cached);
            Assert.Same(first, cachedHit);
            Assert.Equal(v1, v1Cached);
            Assert.Equal("Common", cachedHit[0].Rarity);

            catalog.Invalidate();
            var afterInvalidate = catalog.LoadAll(out var v2);
            Assert.NotSame(first, afterInvalidate);
            Assert.NotEqual(v1, v2);
            Assert.Equal("Rare", afterInvalidate[0].Rarity);

            // HandleLocalePostAsync resolves and invalidates SptAchievementCatalog cleanly.
            var services = new ServiceCollection();
            var phraseCatalog = new ServerPhraseCatalog(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
                Settings = null!,
                Qte = [],
            };
            services.AddSingleton(localeSettings);
            services.AddSingleton(discovery);
            services.AddSingleton(localeCatalog);
            services.AddSingleton(new TraderTaskAssortUnlockIndex(logger, traderLocale, displayNames, traders, templates, phraseCatalog));
            services.AddSingleton(new TraderTaskServiceUnlockIndex(logger, new TraderServiceCatalog(traders), new TraderServiceRewardLabelResolver(phraseCatalog), traderLocale, displayNames, phraseCatalog));
            services.AddSingleton(new HideoutTaskProductionUnlockIndex(logger, new HideoutProductionCatalogFileService(hideout, CreateJsonUtil()), new HideoutLocaleResolver(localeCatalog), displayNames));
            services.AddSingleton(new RaidBoardSnapshotCache());
            services.AddSingleton(taskIndexProvider);
            services.AddSingleton(catalog);
            await using var serviceProvider = services.BuildServiceProvider();

            var postContext = new DefaultHttpContext { RequestServices = serviceProvider };
            postContext.Request.Method = HttpMethods.Post;
            var jsonBytes = Encoding.UTF8.GetBytes("""{"localeCode":"fr"}""");
            postContext.Request.ContentType = "application/json";
            postContext.Request.ContentLength = jsonBytes.Length;
            postContext.Request.Body = new MemoryStream(jsonBytes);
            postContext.Response.Body = new MemoryStream();

            await RaidBoardSettingsEndpoints.HandleLocalePostAsync(postContext, logger);
            await taskIndexProvider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, postContext.Response.StatusCode);
            var afterPost = catalog.LoadAll(out var v3);
            Assert.NotSame(afterInvalidate, afterPost);
            Assert.NotEqual(v2, v3);
            Assert.Equal("Titre Initial", afterPost[0].Name);

            // Mutate French locale dictionary in-place -> cached until HandleLocalePostAsync invalidates.
            frDict[$"{achId} name"] = "Titre Modifie";
            Assert.Same(afterPost, catalog.LoadAll(out _));

            var postSameLocaleContext = new DefaultHttpContext { RequestServices = serviceProvider };
            postSameLocaleContext.Request.Method = HttpMethods.Post;
            postSameLocaleContext.Request.ContentType = "application/json";
            postSameLocaleContext.Request.ContentLength = jsonBytes.Length;
            postSameLocaleContext.Request.Body = new MemoryStream(jsonBytes);
            postSameLocaleContext.Response.Body = new MemoryStream();

            await RaidBoardSettingsEndpoints.HandleLocalePostAsync(postSameLocaleContext, logger);
            await taskIndexProvider.CurrentBackgroundWork;

            var afterSameLocalePost = catalog.LoadAll(out var v4);
            Assert.NotSame(afterPost, afterSameLocalePost);
            Assert.NotEqual(v3, v4);
            Assert.Equal("Titre Modifie", afterSameLocalePost[0].Name);
        }
        finally
        {
            await taskIndexProvider.CurrentBackgroundWork;
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    public void IconResolverResolvesViaImageRouterAndSafeDiskFallbackAndRejectsTraversal()
    {
        var tempDir = CreateTempDirectory("nrc-ach-icons");
        var imagesDir = IOPath.Combine(tempDir, "images", "achievement");
        var outsideDir = IOPath.Combine(tempDir, "outside");
        Directory.CreateDirectory(imagesDir);
        Directory.CreateDirectory(outsideDir);

        try
        {
            byte[] routerPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01];
            byte[] diskPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x02];
            var routerFile = IOPath.Combine(tempDir, "router-icon.png");
            var diskFile = IOPath.Combine(imagesDir, "Rare_29.png");
            var outsideFile = IOPath.Combine(outsideDir, "secret.png");
            File.WriteAllBytes(routerFile, routerPng);
            File.WriteAllBytes(diskFile, diskPng);
            File.WriteAllBytes(outsideFile, diskPng);

            const string routerAchId = "111111111111111111111101";
            const string diskAchId = "111111111111111111111102";
            const string traversalAchId = "111111111111111111111103";
            const string backslashAchId = "111111111111111111111104";
            const string missingAchId = "111111111111111111111105";

            var templates = CreateEmptyTemplateTable();
            templates.Achievements.Add(CreateSimpleAchievement(routerAchId, 1, "/files/achievement/RouterIcon.png"));
            templates.Achievements.Add(CreateSimpleAchievement(diskAchId, 2, "/files/achievement/Rare_29.png"));
            templates.Achievements.Add(CreateSimpleAchievement(traversalAchId, 3, "/files/achievement/../../outside/secret.png"));
            templates.Achievements.Add(CreateSimpleAchievement(backslashAchId, 4, @"..\outside\secret.png"));
            templates.Achievements.Add(CreateSimpleAchievement(missingAchId, 5, "/files/achievement/DoesNotExist.png"));

            var imageRoutes = new ImageRouterService();
            var fileUtil = new FileUtil();
            imageRoutes.AddRoute("/files/achievement/routericon", routerFile);

            var (localeCatalog, displayNames, _) = CreateLocalizationStack(CreateTradersTable());
            var catalog = new SptAchievementCatalog(
                templates,
                CreateJsonUtil(),
                displayNames,
                CreateRewardExtractor(displayNames, localeCatalog),
                new MapLocaleResolver(localeCatalog));

            var resolver = new AchievementIconResolver(catalog, imageRoutes, fileUtil, imagesDir);

            // 1) ImageRouterService resolution
            Assert.True(resolver.TryGetIconFilePath(routerAchId, out var resolvedRouterPath));
            Assert.Equal(routerFile, resolvedRouterPath);
            Assert.Equal($"/raidboard/assets/achievements/{routerAchId}", resolver.GetIconAssetUrl(routerAchId, "/files/achievement/RouterIcon.png"));

            // 2) Safe disk fallback resolution
            Assert.True(resolver.TryGetIconFilePath(diskAchId, out var resolvedDiskPath));
            Assert.Equal(IOPath.GetFullPath(diskFile), resolvedDiskPath);
            Assert.Equal($"/raidboard/assets/achievements/{diskAchId}", resolver.GetIconAssetUrl(diskAchId, "/files/achievement/Rare_29.png"));

            // 3) Traversal and backslash rejections
            Assert.False(resolver.TryGetIconFilePath(traversalAchId, out var traversalPath));
            Assert.Null(traversalPath);
            Assert.Null(resolver.GetIconAssetUrl(traversalAchId, "/files/achievement/../../outside/secret.png"));
            Assert.Null(resolver.GetIconAssetUrl(diskAchId, "/files/achievement/%2e%2e/outside/secret.png"));

            Assert.False(resolver.TryGetIconFilePath(backslashAchId, out var backslashPath));
            Assert.Null(backslashPath);
            Assert.Null(resolver.GetIconAssetUrl(backslashAchId, @"..\outside\secret.png"));

            Assert.False(resolver.TryGetIconFilePath("../outside/secret", out _));
            Assert.False(resolver.TryGetIconFilePath("foo/bar", out _));
            Assert.False(resolver.TryGetIconFilePath(null, out _));

            // 4) Missing file returns false & null asset URL
            Assert.False(resolver.TryGetIconFilePath(missingAchId, out var missingPath));
            Assert.Null(missingPath);
            Assert.Null(resolver.GetIconAssetUrl(missingAchId, "/files/achievement/DoesNotExist.png"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    [Fact]
    public async Task SnapshotProviderAndEndpointsComputeLiveProgressSummaryCachingAndServeAssets()
    {
        var tempDir = CreateTempDirectory("nrc-ach-snapshot");
        var imagesDir = IOPath.Combine(tempDir, "images");
        Directory.CreateDirectory(imagesDir);

        try
        {
            byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            File.WriteAllBytes(IOPath.Combine(imagesDir, "Rare_29.png"), pngBytes);

            const string unlockedCommonId = "aaaa00000000000000000010";
            const string partialRareId = "aaaa00000000000000000020";
            const string customLegendaryId = "aaaa00000000000000000030";
            const string condUnlockedId = "cccc00000000000000000010";
            const string condPartial1Id = "cccc00000000000000000021";
            const string condPartial2Id = "cccc00000000000000000022";
            const string condLegendaryId = "cccc00000000000000000030";

            var templates = CreateEmptyTemplateTable();
            templates.Achievements.Add(new Achievement
            {
                Id = new MongoId(partialRareId),
                Index = 20,
                ImageUrl = "/files/achievement/Rare_29.png",
                AssetPath = string.Empty,
                InstantComplete = false,
                ShowNotificationsInGame = false,
                prefab = string.Empty,
                Rarity = "Rare",
                Side = "Pmc",
                Hidden = false,
                ShowConditions = true,
                ShowProgress = true,
                ProgressBarEnabled = true,
                Rewards = [],
                Conditions = new AchievementQuestConditionTypes
                {
                    AvailableForFinish =
                    [
                        new QuestCondition
                        {
                            Id = new MongoId(condPartial1Id),
                            DynamicLocale = false,
                            ConditionType = "CounterCreator",
                            Value = 10d,
                            Counter = new QuestConditionCounter
                            {
                                Id = "c-partial-1",
                                Conditions =
                                [
                                    new QuestConditionCounterCondition
                                    {
                                        ConditionType = "ExitStatus",
                                        Status = ["Survived"],
                                    },
                                ],
                            },
                        },
                        new QuestCondition
                        {
                            Id = new MongoId(condPartial2Id),
                            DynamicLocale = false,
                            ConditionType = "CounterCreator",
                            Value = 2d,
                            Counter = new QuestConditionCounter
                            {
                                Id = "c-partial-2",
                                Conditions =
                                [
                                    new QuestConditionCounterCondition
                                    {
                                        ConditionType = "Kills",
                                        Target = new ListOrT<string>(null!, "AnyPmc"),
                                    },
                                ],
                            },
                        },
                    ],
                },
            });

            templates.Achievements.Add(new Achievement
            {
                Id = new MongoId(unlockedCommonId),
                Index = 10,
                ImageUrl = "/files/achievement/Missing.png",
                AssetPath = string.Empty,
                InstantComplete = false,
                ShowNotificationsInGame = false,
                prefab = string.Empty,
                Rarity = "Common",
                Side = "Pmc",
                Hidden = false,
                ShowConditions = true,
                ShowProgress = false,
                ProgressBarEnabled = false,
                Rewards = [],
                Conditions = new AchievementQuestConditionTypes
                {
                    AvailableForFinish =
                    [
                        new QuestCondition
                        {
                            Id = new MongoId(condUnlockedId),
                            DynamicLocale = false,
                            ConditionType = "CounterCreator",
                            Value = 5d,
                        },
                    ],
                },
            });

            templates.CustomAchievements.Add(new Achievement
            {
                Id = new MongoId(customLegendaryId),
                Index = 20, // Same Index as partialRareId -> tie-break by Name OrdinalIgnoreCase
                ImageUrl = string.Empty,
                AssetPath = string.Empty,
                InstantComplete = false,
                ShowNotificationsInGame = false,
                ShowProgress = false,
                prefab = string.Empty,
                Rarity = "Legendary",
                Side = "All",
                Hidden = true,
                ShowConditions = false,
                ProgressBarEnabled = false,
                Rewards = [],
                Conditions = new AchievementQuestConditionTypes
                {
                    AvailableForFinish =
                    [
                        new QuestCondition
                        {
                            Id = new MongoId(condLegendaryId),
                            DynamicLocale = false,
                            ConditionType = "CounterCreator",
                            Value = 4d,
                        },
                    ],
                },
            });

            var locales = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{unlockedCommonId} name"] = "First Step",
                    [$"{unlockedCommonId} description"] = "Completed first step.",
                    [$"{partialRareId} name"] = "Zulu Survivor",
                    [$"{partialRareId} description"] = "Survive and fight.",
                    [$"{customLegendaryId} name"] = "Alpha Legend",
                    [$"{customLegendaryId} description"] = "Custom legendary feat.",
                },
            };

            const long unlockTimestamp = 1715000123L;
            var profileA = new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId) },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SptInfo { Nickname = "Alpha", Side = "Usec", Level = 42, Experience = 1_500_000 },
                        Achievements = new Dictionary<MongoId, long>
                        {
                            [new MongoId(unlockedCommonId)] = unlockTimestamp,
                        },
                        TaskConditionCounters = new Dictionary<MongoId, TaskConditionCounter>
                        {
                            // condPartial1: 5/10 (0.5), condPartial2: 2/2 (1.0) -> avg 0.75 -> 75%
                            [new MongoId(condPartial1Id)] = new TaskConditionCounter { Id = new MongoId(condPartial1Id), Value = 5 },
                            [new MongoId(condPartial2Id)] = new TaskConditionCounter { Id = new MongoId(condPartial2Id), Value = 3 }, // clamped to target 2
                            // Unrelated task counter should not be needed
                            [new MongoId("999999999999999999999999")] = new TaskConditionCounter { Value = 99 },
                        },
                    },
                },
            };

            // Profile B has null Achievements & TaskConditionCounters dictionaries
            var profileB = new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileBId) },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SptInfo { Nickname = "EmptyDicts", Side = "Bear", Level = 1 },
                        Achievements = null!,
                        TaskConditionCounters = null!,
                    },
                },
            };

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var (localeCatalog, displayNames, _) = CreateLocalizationStack(CreateTradersTable(), locales);
            var catalog = new SptAchievementCatalog(
                templates,
                CreateJsonUtil(),
                displayNames,
                CreateRewardExtractor(displayNames, localeCatalog),
                new MapLocaleResolver(localeCatalog));
            var iconResolver = new AchievementIconResolver(catalog, new ImageRouterService(), new FileUtil(), imagesDir);
            var profiles = new Dictionary<MongoId, SptProfile>
            {
                [new MongoId(ProfileAId)] = profileA,
                [new MongoId(ProfileBId)] = profileB,
            };
            var profileReads = 0;
            var store = new SelectedProfileStore(logger, IOPath.Combine(tempDir, "profile-selection.json"));
            store.SaveSelectedProfileId(ProfileAId);
            var selection = new ProfileSelectionService(() =>
            {
                profileReads++;
                return profiles;
            }, new ActiveProfileTracker(null!), store);
            var profileResolver = new SelectedPmcProfileResolver(selection);
            var cache = new RaidBoardSnapshotCache();
            var provider = new ProfileAchievementProgressSnapshotProvider(
                profileResolver,
                catalog,
                iconResolver,
                displayNames,
                cache);

            // 1) Snapshot provider assertions for Profile A
            var snapshot = provider.Build(ProfileAId);
            Assert.Equal(RaidBoardVersions.ApiVersion, snapshot.ApiVersion);
            Assert.NotEmpty(snapshot.AchievementsVersion);
            Assert.Equal(ProfileAId, snapshot.Profile.ProfileId);
            Assert.Equal("Alpha", snapshot.Profile.Nickname);

            Assert.Equal(3, snapshot.Summary.Total);
            Assert.Equal(1, snapshot.Summary.Unlocked);
            Assert.Equal(1, snapshot.Summary.CommonTotal);
            Assert.Equal(1, snapshot.Summary.CommonUnlocked);
            Assert.Equal(1, snapshot.Summary.RareTotal);
            Assert.Equal(0, snapshot.Summary.RareUnlocked);
            Assert.Equal(1, snapshot.Summary.LegendaryTotal);
            Assert.Equal(0, snapshot.Summary.LegendaryUnlocked);

            // Sorted by Index (10, 20, 20), then Name ("Alpha Legend" < "Zulu Survivor")
            Assert.Equal(unlockedCommonId, snapshot.Achievements[0].AchievementId);
            Assert.Equal(customLegendaryId, snapshot.Achievements[1].AchievementId);
            Assert.Equal(partialRareId, snapshot.Achievements[2].AchievementId);

            var unlockedAch = snapshot.Achievements[0];
            Assert.True(unlockedAch.IsUnlocked);
            Assert.Equal(unlockTimestamp, unlockedAch.UnlockedAtUnix);
            Assert.Equal(100, unlockedAch.ProgressPercent);
            Assert.Null(unlockedAch.ImageUrl);
            var unlockedCond = Assert.Single(unlockedAch.Conditions);
            Assert.Equal(5d, unlockedCond.Current);
            Assert.Equal(5d, unlockedCond.Target);
            Assert.True(unlockedCond.IsComplete);

            var partialAch = snapshot.Achievements[2];
            Assert.False(partialAch.IsUnlocked);
            Assert.Null(partialAch.UnlockedAtUnix);
            Assert.Equal(75, partialAch.ProgressPercent);
            Assert.Equal($"/raidboard/assets/achievements/{partialRareId}", partialAch.ImageUrl);
            Assert.Equal(5d, partialAch.Conditions[0].Current);
            Assert.False(partialAch.Conditions[0].IsComplete);
            Assert.Equal(2d, partialAch.Conditions[1].Current); // clamped from 3 -> 2
            Assert.True(partialAch.Conditions[1].IsComplete);

            // 2) Graceful null dictionaries for Profile B
            var emptyProfileSnapshot = provider.Build(ProfileBId);
            Assert.Equal(0, emptyProfileSnapshot.Summary.Unlocked);
            Assert.All(emptyProfileSnapshot.Achievements, a =>
            {
                Assert.False(a.IsUnlocked);
                Assert.Null(a.UnlockedAtUnix);
                Assert.Equal(0, a.ProgressPercent);
            });

            // Compare a cold unified poll with independently computed domain versions.
            var jsonUtil = CreateJsonUtil();
            var tree = new TaskTreeIndexResponseDto(RaidBoardVersions.ApiVersion, "poll-index", "utc", 1,
                new TaskTreeIndexStatsDto(0, 0, 0, 0), []);
            var index = RequiredItemsInventoryTests.CreateTaskIndexProvider(tree, tempDir, jsonUtil, logger, selection);
            var areas = new HideoutCatalogFileService(InternalVersioningAndSchemasTests.CreateEmptyHideoutTable(), jsonUtil);
            var skillNames = new SkillDisplayNameResolver(displayNames);
            var status = new ProfileTaskStatusSnapshotProvider(profileResolver, index, new TaskStatusVersionCache(), cache);
            var items = new ProfileRequiredItemInventorySnapshotProvider(profileResolver, index, new ProfileInventoryCounter(), areas, cache);
            var hideout = new ProfileHideoutProgressSnapshotProvider(profileResolver, areas, new HideoutLocaleResolver(localeCatalog),
                displayNames, new FirInventoryCounter(), skillNames, cache, taskIndexProvider: index);
            var skills = new ProfileSkillProgressSnapshotProvider(profileResolver, index,
                new TaskSkillRequirementCatalog(templates, jsonUtil), skillNames, cache);
            var resolved = new SelectedPmcProfileResult(profileResolver.Resolve(ProfileAId));
            Assert.NotEqual(hideout.BuildVersion(resolved, tree).HideoutVersion,
                hideout.BuildVersion(resolved, tree with { IndexVersion = "updated" }).HideoutVersion);
            var expected = new RaidBoardVersionsResponseDto(
                RaidBoardVersions.ApiVersion, tree.IndexVersion, ProfileAId,
                status.BuildStatusVersion(ProfileAId).StatusVersion, items.BuildVersion(ProfileAId).ItemsVersion,
                hideout.BuildVersion(ProfileAId).HideoutVersion, skills.BuildVersion(ProfileAId).SkillsVersion,
                snapshot.AchievementsVersion);
            cache.Clear();

            await using var serviceProvider = new ServiceCollection()
                .AddSingleton(profileResolver).AddSingleton(index)
                .AddSingleton(status).AddSingleton(items).AddSingleton(hideout).AddSingleton(skills)
                .AddSingleton(provider).AddSingleton(iconResolver).BuildServiceProvider();

            profileReads = 0;
            var verContext = CreateGetContext(serviceProvider, $"?profileId={ProfileAId}");
            await RaidBoardProgressEndpoints.HandleVersionsAsync(verContext, logger);
            Assert.Equal(StatusCodes.Status200OK, verContext.Response.StatusCode);
            Assert.Equal("no-store", verContext.Response.Headers.CacheControl.ToString());
            string resolvedVersion;
            using (var verDoc = ReadResponseJson(verContext))
            {
                resolvedVersion = verDoc.RootElement.GetProperty("achievementsVersion").GetString()!;
                Assert.Equal(snapshot.AchievementsVersion, resolvedVersion);
                Assert.Equal(1, profileReads);
                Assert.Equal(expected, verDoc.RootElement.Deserialize<RaidBoardVersionsResponseDto>());
            }

            profileReads = 0;
            var selectedContext = CreateGetContext(serviceProvider);
            await RaidBoardProgressEndpoints.HandleVersionsAsync(selectedContext, logger);
            Assert.Equal(1, profileReads);
            using var selectedResponse = ReadResponseJson(selectedContext);
            Assert.Equal(expected, selectedResponse.RootElement.Deserialize<RaidBoardVersionsResponseDto>());

            profileReads = 0;
            var otherContext = CreateGetContext(serviceProvider, $"?profileId={ProfileBId}");
            await RaidBoardProgressEndpoints.HandleVersionsAsync(otherContext, logger);
            Assert.Equal(1, profileReads);
            using var otherResponse = ReadResponseJson(otherContext);
            var other = otherResponse.RootElement.Deserialize<RaidBoardVersionsResponseDto>()!;
            Assert.Equal(ProfileBId, other.ProfileId);
            Assert.Equal(expected.IndexVersion, other.IndexVersion);
            Assert.Equal(emptyProfileSnapshot.AchievementsVersion, other.AchievementsVersion);
            Assert.Equal(ProfileAId, store.TryGetSelectedProfileId());

            async Task AssertUnchanged(string domain, string version, Func<HttpContext, ISptLogger<NyxRaidCompanionMod>, Task> handler)
            {
                var context = CreateGetContext(serviceProvider, $"?profileId={ProfileAId}&known{domain}Version={version}");
                await handler(context, logger);
                Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
                using var response = ReadResponseJson(context);
                Assert.True(response.RootElement.GetProperty("unchanged").GetBoolean());
                Assert.Equal(version, response.RootElement.GetProperty($"{domain.ToLowerInvariant()}Version").GetString());
            }

            await AssertUnchanged("Status", expected.StatusVersion, RaidBoardProgressEndpoints.HandleStatusAsync);
            await AssertUnchanged("Items", expected.ItemsVersion, RaidBoardProgressEndpoints.HandleItemsAsync);
            await AssertUnchanged("Hideout", expected.HideoutVersion, RaidBoardProgressEndpoints.HandleHideoutAsync);
            await AssertUnchanged("Skills", expected.SkillsVersion, RaidBoardProgressEndpoints.HandleSkillsAsync);

            // Unchanged short-circuit
            var unchangedContext = CreateGetContext(
                serviceProvider,
                $"?profileId={ProfileAId}&knownAchievementsVersion={resolvedVersion}");
            await RaidBoardProgressEndpoints.HandleAchievementsAsync(unchangedContext, logger);
            Assert.Equal(StatusCodes.Status200OK, unchangedContext.Response.StatusCode);
            using (var unchangedDoc = ReadResponseJson(unchangedContext))
            {
                Assert.True(unchangedDoc.RootElement.GetProperty("unchanged").GetBoolean());
                Assert.Equal(resolvedVersion, unchangedDoc.RootElement.GetProperty("achievementsVersion").GetString());
                Assert.False(unchangedDoc.RootElement.TryGetProperty("achievements", out _));
            }

            // Stale version returns full payload with camelCase JSON properties
            var fullContext = CreateGetContext(
                serviceProvider,
                $"?profileId={ProfileAId}&knownAchievementsVersion=stale-version");
            await RaidBoardProgressEndpoints.HandleAchievementsAsync(fullContext, logger);
            Assert.Equal(StatusCodes.Status200OK, fullContext.Response.StatusCode);
            using (var fullDoc = ReadResponseJson(fullContext))
            {
                Assert.Equal(resolvedVersion, fullDoc.RootElement.GetProperty("achievementsVersion").GetString());
                Assert.Equal(3, fullDoc.RootElement.GetProperty("summary").GetProperty("total").GetInt32());
                Assert.Equal(3, fullDoc.RootElement.GetProperty("achievements").GetArrayLength());
            }

            // Icon asset endpoint: 200 -> 304 -> 404
            var iconOkContext = CreateGetContext(serviceProvider);
            iconOkContext.Request.RouteValues["iconFile"] = partialRareId;
            await RaidBoardUiEndpoints.WriteAchievementIconAsync(iconOkContext);
            Assert.Equal(StatusCodes.Status200OK, iconOkContext.Response.StatusCode);
            Assert.Equal("image/png", iconOkContext.Response.ContentType);
            var etag = iconOkContext.Response.Headers.ETag.ToString();
            Assert.False(string.IsNullOrWhiteSpace(etag));
            iconOkContext.Response.Body.Position = 0;
            Assert.Equal(pngBytes, ((MemoryStream)iconOkContext.Response.Body).ToArray());

            var icon304Context = CreateGetContext(serviceProvider);
            icon304Context.Request.RouteValues["iconFile"] = partialRareId;
            icon304Context.Request.Headers.IfNoneMatch = etag;
            await RaidBoardUiEndpoints.WriteAchievementIconAsync(icon304Context);
            Assert.Equal(StatusCodes.Status304NotModified, icon304Context.Response.StatusCode);

            var icon404Context = CreateGetContext(serviceProvider);
            icon404Context.Request.RouteValues["iconFile"] = unlockedCommonId;
            await RaidBoardUiEndpoints.WriteAchievementIconAsync(icon404Context);
            Assert.Equal(StatusCodes.Status404NotFound, icon404Context.Response.StatusCode);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDir);
        }
    }

    private static Achievement CreateSimpleAchievement(string id, int index, string imageUrl)
        => new()
        {
            Id = new MongoId(id),
            Index = index,
            ImageUrl = imageUrl,
            AssetPath = string.Empty,
            InstantComplete = false,
            ShowNotificationsInGame = false,
            ShowProgress = false,
            prefab = string.Empty,
            Rarity = "Common",
            Side = "Pmc",
            Hidden = false,
            ShowConditions = true,
            ProgressBarEnabled = true,
            Rewards = [],
            Conditions = new AchievementQuestConditionTypes { AvailableForFinish = [] },
        };

    private static TradersTable CreateTradersTable()
        => new()
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
            [new MongoId(TherapistId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(TherapistId), Nickname = "Therapist" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };

    private static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames, SptLocaleCatalog LocaleCatalog) CreateLocalizationStack(
        TradersTable traders,
        Dictionary<string, Dictionary<string, string>>? localesByCode = null,
        LocaleSettingsStore? localeSettings = null)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();

        var global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase);
        if (localesByCode is not null)
        {
            foreach (var (code, entries) in localesByCode)
            {
                var dict = new GlobalLocaleDictionary();
                foreach (var (k, v) in entries)
                {
                    dict[k] = v;
                }

                global[code] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true);
            }
        }

        var localeTable = new LocaleTable
        {
            Global = global,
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
                }),
            localeSettings);
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNameResolver, localeCatalog);
    }

    private static TaskIndexRewardExtractor CreateRewardExtractor(
        SptDisplayNameResolver displayNames,
        SptLocaleCatalog localeCatalog)
        => new(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames));

    private static DefaultHttpContext CreateGetContext(IServiceProvider services, string? queryString = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    private static JsonUtil CreateJsonUtil()
        => new([new SptJsonConverterRegistrator()]);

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
            LeagueRanks = [],
        };

    private static string CreateTempDirectory(string prefix)
    {
        var path = IOPath.Combine(IOPath.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
