using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;
using SptQuestStatus = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptHideoutCatalogTests
{
    [Fact]
    public void PlayerFacingAreasKeepHiddenRootsAndExcludeChildAreas()
    {
        var hideout = CreateHideoutTable();
        var root = CreateArea((HideoutAreas)24);
        foreach (var stage in root.Stages!.Values)
        {
            stage.DisplayInterface = false;
        }

        var child = CreateArea((HideoutAreas)25);
        child.ParentArea = root.Id;
        hideout.Areas!.Add(root);
        hideout.Areas.Add(child);

        var catalog = new HideoutCatalogFileService(hideout, CreateJsonUtil());
        var definitions = catalog.LoadAreas(out _);
        var playerFacing = catalog.LoadPlayerFacingAreas(out _);
        Assert.Same(playerFacing, catalog.LoadPlayerFacingAreas(out _));
        Assert.Equal(ProfileHideoutProgressSnapshotProvider.SelectPlayerFacingAreas(definitions), playerFacing);
        catalog.Invalidate();
        Assert.NotSame(playerFacing, catalog.LoadPlayerFacingAreas(out _));

        Assert.Null(Assert.Single(definitions, area => area.Type == 24).ParentAreaId);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(definitions, area => area.Type == 25).ParentAreaId));
        Assert.Contains(playerFacing, area => area.Type == 24);
        Assert.DoesNotContain(playerFacing, area => area.Type == 25);
    }

    [Fact]
    public void AreaCatalogObservesLateAndInPlaceAreaMutationsButDoesNotDuplicateCustomAreas()
    {
        var hideout = CreateHideoutTable();
        var catalog = new HideoutCatalogFileService(hideout, CreateJsonUtil());

        Assert.Empty(catalog.LoadAreas(out var emptyVersion));
        Assert.Empty(emptyVersion);

        var requirement = new StageRequirement
        {
            AreaType = (int)HideoutAreas.Security,
            RequiredLevel = 1,
            TemplateId = default,
            TraderId = default,
            Type = "Area"
        };
        hideout.Areas!.Add(CreateArea(HideoutAreas.Workbench, requirement));
        hideout.CustomAreas!.Add(CreateArea(HideoutAreas.CircleOfCultists));

        var first = catalog.LoadAreas(out var firstVersion);
        requirement.RequiredLevel = 2;
        var cachedBeforeInvalidate = catalog.LoadAreas(out var cachedVersion);
        catalog.Invalidate();
        var second = catalog.LoadAreas(out var secondVersion);
        hideout.Areas!.Add(CreateArea(HideoutAreas.Library));
        var third = catalog.LoadAreas(out var thirdVersion);
        var unchanged = catalog.LoadAreas(out var unchangedVersion);

        var firstArea = Assert.Single(first);
        Assert.Equal((int)HideoutAreas.Workbench, firstArea.Type);
        Assert.Equal(1, ReadInt(Assert.Single(firstArea.Stages[1].Requirements).Payload, "requiredLevel"));
        Assert.Same(first, cachedBeforeInvalidate);
        Assert.Equal(firstVersion, cachedVersion);
        Assert.Equal(1, ReadInt(Assert.Single(cachedBeforeInvalidate[0].Stages[1].Requirements).Payload, "requiredLevel"));
        Assert.Equal(2, ReadInt(Assert.Single(second[0].Stages[1].Requirements).Payload, "requiredLevel"));
        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Equal(2, third.Count);
        Assert.DoesNotContain(third, area => area.Type == (int)HideoutAreas.CircleOfCultists);
        Assert.NotEqual(secondVersion, thirdVersion);
        Assert.Same(third, unchanged);
        Assert.Equal(thirdVersion, unchangedVersion);
    }

    [Fact]
    public void ProductionCatalogIncludesEveryTypedSectionAndObservesRequirementMutations()
    {
        var hideout = CreateHideoutTable();
        var catalog = new HideoutProductionCatalogFileService(hideout, CreateJsonUtil());
        Assert.Empty(catalog.LoadRecipes(out _));

        var taskRequirement = new Requirement
        {
            QuestId = new MongoId("aaaaaaaaaaaaaaaaaaaaaaaa"),
            Type = "QuestComplete"
        };

        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "111111111111111111111111",
            areaType: HideoutAreas.Workbench,
            endProductTpl: "222222222222222222222222",
            count: 2,
            locked: true,
            requirements:
            [
                new Requirement
                {
                    AreaType = (int)HideoutAreas.Workbench,
                    RequiredLevel = 3,
                    Type = "Area"
                },
                taskRequirement
            ]));
        hideout.Production!.ScavRecipes!.Add(new ScavRecipe
        {
            Id = new MongoId("333333333333333333333333"),
            Requirements =
            [
                new Requirement
                {
                    TemplateId = new MongoId("444444444444444444444444"),
                    Count = 1,
                    Type = "Item"
                }
            ],
            EndProducts = null!,
            ProductionTime = 0
        });
        hideout.Production!.CultistRecipes!.Add(new CultistRecipe
        {
            Id = new MongoId("555555555555555555555555")
        });

        var first = catalog.LoadRecipes(out var firstVersion);
        taskRequirement.QuestId = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb");
        var cachedBeforeInvalidate = catalog.LoadRecipes(out var cachedVersion);
        catalog.Invalidate();
        var second = catalog.LoadRecipes(out var secondVersion);
        var unchanged = catalog.LoadRecipes(out var unchangedVersion);

        Assert.Equal(3, first.Count);
        Assert.Same(first, cachedBeforeInvalidate);
        Assert.Equal(firstVersion, cachedVersion);
        var ordinary = Assert.Single(first, recipe => recipe.Section.Equals("recipes", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((int)HideoutAreas.Workbench, ordinary.AreaType);
        Assert.Equal(3, ordinary.RequiredAreaLevel);
        Assert.Equal("222222222222222222222222", ordinary.EndProductTpl);
        Assert.Equal(2, ordinary.Count);
        Assert.True(ordinary.IsLocked);
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaa", Assert.Single(ordinary.TaskIds));
        Assert.Single(first, recipe => recipe.Section.Equals("scavRecipes", StringComparison.OrdinalIgnoreCase));
        Assert.Single(first, recipe => recipe.Section.Equals("cultistRecipes", StringComparison.OrdinalIgnoreCase));

        var changedOrdinary = Assert.Single(second, recipe => recipe.Section.Equals("recipes", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("bbbbbbbbbbbbbbbbbbbbbbbb", Assert.Single(changedOrdinary.TaskIds));
        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Same(second, unchanged);
        Assert.Equal(secondVersion, unchangedVersion);
    }

    [Fact]
    public void StageConstructionTimeAndProductionTimeAndContinuousAreParsed()
    {
        var hideout = CreateHideoutTable();
        var area = CreateArea(HideoutAreas.Heating);
        area.Stages!["0"].ConstructionTime = 0;
        area.Stages["1"].ConstructionTime = 7201;
        area.Stages["2"] = CreateStage(constructionTime: -10);
        hideout.Areas!.Add(area);

        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "111111111111111111111111",
            areaType: HideoutAreas.Workbench,
            endProductTpl: "222222222222222222222222",
            productionTime: 3600,
            continuous: false));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: "111111111111111111111112",
            areaType: HideoutAreas.BitcoinFarm,
            endProductTpl: "59faff1d86f7746c51718c9c",
            productionTime: 0,
            continuous: true));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: "111111111111111111111113",
            areaType: HideoutAreas.WaterCloset,
            endProductTpl: "222222222222222222222223",
            productionTime: -5));

        var areaCatalog = new HideoutCatalogFileService(hideout, CreateJsonUtil());
        var parsedArea = Assert.Single(areaCatalog.LoadAreas(out _));
        Assert.Null(parsedArea.Stages[0].ConstructionTimeSeconds);
        Assert.Equal(7201, parsedArea.Stages[1].ConstructionTimeSeconds);
        Assert.Null(parsedArea.Stages[2].ConstructionTimeSeconds);

        var prodCatalog = new HideoutProductionCatalogFileService(hideout, CreateJsonUtil());
        var recipes = prodCatalog.LoadRecipes(out _);
        Assert.Equal(3, recipes.Count);

        var workbench = Assert.Single(recipes, r => r.RecipeId == "111111111111111111111111");
        Assert.Equal(3600, workbench.ProductionTimeSeconds);
        Assert.False(workbench.Continuous);

        var btc = Assert.Single(recipes, r => r.RecipeId == "111111111111111111111112");
        Assert.Equal(0, btc.ProductionTimeSeconds);
        Assert.True(btc.Continuous);

        var neg = Assert.Single(recipes, r => r.RecipeId == "111111111111111111111113");
        Assert.Null(neg.ProductionTimeSeconds);
        Assert.False(neg.Continuous);
    }

    [Fact]
    public async Task ManualRebuildEndpointInvalidatesCatalogAndSnapshotCaches()
    {
        var jsonUtil = CreateJsonUtil();
        var hideout = CreateHideoutTable();
        var stageRequirement = new StageRequirement
        {
            AreaType = (int)HideoutAreas.Security,
            RequiredLevel = 1,
            Type = "Area"
        };
        hideout.Areas!.Add(CreateArea(HideoutAreas.Workbench, stageRequirement));

        var taskRequirement = new Requirement
        {
            QuestId = new MongoId("aaaaaaaaaaaaaaaaaaaaaaaa"),
            Type = "QuestComplete"
        };
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "111111111111111111111111",
            areaType: HideoutAreas.Workbench,
            endProductTpl: "222222222222222222222222",
            requirements: [taskRequirement]));

        var achievement = new Achievement
        {
            Id = new MongoId("aaaa11111111111111111111"),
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

        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(static () => new GlobalLocaleDictionary(), cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var itemCatalog = new SptItemTemplateCatalog(templates);
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames));

        var areaCatalog = new HideoutCatalogFileService(hideout, jsonUtil);
        var prodCatalog = new HideoutProductionCatalogFileService(hideout, jsonUtil);
        var achievementCatalog = new SptAchievementCatalog(
            templates,
            jsonUtil,
            displayNames,
            rewardExtractor,
            new MapLocaleResolver(localeCatalog));
        var snapshotCache = new RaidBoardSnapshotCache();

        var areaBefore = areaCatalog.LoadAreas(out _);
        var prodBefore = prodCatalog.LoadRecipes(out _);
        var achBefore = achievementCatalog.LoadAll(out _);
        var cachedObj = new object();
        Assert.Same(cachedObj, snapshotCache.GetOrCreate("status", "p1", TimeSpan.FromMinutes(5), () => cachedObj));

        stageRequirement.RequiredLevel = 3;
        taskRequirement.QuestId = new MongoId("cccccccccccccccccccccccc");
        achievement.Rarity = "Legendary";

        // Before manual rebuild, all 3 catalogs serve cached snapshots without re-serializing.
        Assert.Same(areaBefore, areaCatalog.LoadAreas(out _));
        Assert.Same(prodBefore, prodCatalog.LoadRecipes(out _));
        Assert.Same(achBefore, achievementCatalog.LoadAll(out _));

        var runtimeState = new TaskIndexRuntimeState();
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var taskIndexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        var services = new ServiceCollection();
        services.AddSingleton(areaCatalog);
        services.AddSingleton(prodCatalog);
        services.AddSingleton(achievementCatalog);
        services.AddSingleton(snapshotCache);
        services.AddSingleton(taskIndexProvider);
        await using var serviceProvider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = serviceProvider };
        context.Request.Method = HttpMethods.Post;
        context.Response.Body = new MemoryStream();

        try
        {
            await RaidBoardAdminEndpoints.HandleManualRebuildAsync(context, logger);
        }
        finally
        {
            await taskIndexProvider.CurrentBackgroundWork;
        }

        Assert.Equal(StatusCodes.Status202Accepted, context.Response.StatusCode);

        var areaAfter = areaCatalog.LoadAreas(out _);
        var prodAfter = prodCatalog.LoadRecipes(out _);
        var achAfter = achievementCatalog.LoadAll(out _);
        var replacementObj = new object();
        Assert.Same(replacementObj, snapshotCache.GetOrCreate("status", "p1", TimeSpan.FromMinutes(5), () => replacementObj));

        Assert.NotSame(areaBefore, areaAfter);
        Assert.Equal(3, ReadInt(Assert.Single(areaAfter[0].Stages[1].Requirements).Payload, "requiredLevel"));
        Assert.NotSame(prodBefore, prodAfter);
        Assert.Equal("cccccccccccccccccccccccc", Assert.Single(prodAfter[0].TaskIds));
        Assert.NotSame(achBefore, achAfter);
        Assert.Equal("Legendary", achAfter[0].Rarity);
    }

    [Fact]
    public async Task HideoutTaskProductionUnlockIndexHandlesConcurrentReadsRefreshAndInvalidateSafely()
    {
        var hideout = CreateHideoutTable();
        const string taskId = "aaaaaaaaaaaaaaaaaaaaaaaa";
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "111111111111111111111111",
            areaType: HideoutAreas.Workbench,
            endProductTpl: "222222222222222222222222",
            locked: true,
            requirements:
            [
                new Requirement { Type = "QuestComplete", QuestId = new MongoId(taskId) },
            ]));

        var jsonUtil = CreateJsonUtil();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var templates = CreateEmptyTemplateTable();
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(static () => new GlobalLocaleDictionary(), cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var itemCatalog = new SptItemTemplateCatalog(templates);
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            new TaskLocaleTextResolver(localeCatalog),
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));
        var index = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            displayNames);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var tasks = new List<Task>();
        for (var i = 0; i < 6; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (var iter = 0; iter < 150 && !cts.IsCancellationRequested; iter++)
                {
                    var rewards = index.GetRewardsForTask(taskId);
                    Assert.Single(rewards);
                    if (iter % 15 == 0)
                    {
                        index.Invalidate();
                    }
                    else if (iter % 20 == 0)
                    {
                        index.Refresh();
                    }
                }
            }, cts.Token));
        }

        await Task.WhenAll(tasks);
    }

    [Fact]
    public void SnapshotHandlesUnlockedRecipesActiveCraftToolsPausedCraftsStageGatesAndSpendableScope()
    {
        const string profileId = "111111111111111111111199";
        const string stashRootId = "650000000000000000000001";
        const string sortingRootId = "650000000000000000000002";
        const string equipmentRootId = "650000000000000000000003";
        const string weaponStandRootId = "650000000000000000000004";
        const string junkboxId = "650000000000000000000005";

        const string materialTpl = "57347b8b24597737dd42e192";
        const string toolInCraftTpl = "590c2e1186f77425357b6124";
        const string endProductTpl = "59faff1d86f7746c51718c9c";
        const string unlockedRecipeId = "750000000000000000000001";
        const string stillLockedRecipeId = "750000000000000000000002";
        const string pausedCraftId = "750000000000000000000003";
        const string scavCraftId = "750000000000000000000004";
        const string doneTaskId = "850000000000000000000001";
        const string missingTaskId = "850000000000000000000002";
        const string unlockedTraderId = "5a7c2eca46aef81a7ca2145d"; // Mechanic
        const string lockedTraderId = "5c0647fdd443bc2504c2d371";   // Jaeger

        var hideout = CreateHideoutTable();
        var taskCompleteDoneReq = new StageRequirement
        {
            Type = "QuestComplete",
            ExtensionData = new() { ["questId"] = doneTaskId },
        };
        var taskCompleteMissingReq = new StageRequirement
        {
            Type = "QuestComplete",
            ExtensionData = new() { ["questId"] = missingTaskId },
        };
        var traderUnlockedReq = new StageRequirement
        {
            Type = "TraderUnlock",
            TraderId = new MongoId(unlockedTraderId),
        };
        var traderLockedReq = new StageRequirement
        {
            Type = "TraderUnlock",
            TraderId = new MongoId(lockedTraderId),
        };
        var materialReq = new StageRequirement
        {
            Type = "Item",
            TemplateId = new MongoId(materialTpl),
            Count = 3,
            IsSpawnedInSession = false,
        };

        hideout.Areas!.Add(CreateArea(HideoutAreas.Workbench, taskCompleteDoneReq, traderUnlockedReq, materialReq));
        hideout.Areas.Add(CreateArea(HideoutAreas.Library, taskCompleteMissingReq, traderLockedReq));

        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: unlockedRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: endProductTpl,
            count: 1,
            productionTime: 3600,
            locked: true,
            requirements:
            [
                new Requirement { Type = "QuestComplete", QuestId = new MongoId(doneTaskId) },
                new Requirement { Type = "Tool", TemplateId = new MongoId(toolInCraftTpl) },
                new Requirement { Type = "Item", TemplateId = new MongoId(materialTpl), Count = 3 },
            ]));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: stillLockedRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: endProductTpl,
            count: 1,
            productionTime: 1200,
            locked: true));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: pausedCraftId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: endProductTpl,
            count: 1,
            productionTime: 3600,
            locked: false));
        hideout.Production.ScavRecipes!.Add(new ScavRecipe
        {
            Id = new MongoId(scavCraftId),
            ProductionTime = 5400d,
            Requirements = [],
            EndProducts = null!,
        });

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "HideoutTester", Side = "Usec", Level = 20 },
            UnlockedInfo = new UnlockedInfo
            {
                UnlockedProductionRecipe = [new MongoId(unlockedRecipeId)],
            },
            Quests =
            [
                new SptQuestStatus
                {
                    QId = new MongoId(doneTaskId),
                    StartTime = 0L,
                    Status = QuestStatusEnum.Success,
                    StatusTimers = new Dictionary<QuestStatusEnum, double>(),
                },
            ],
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [new MongoId(unlockedTraderId)] = new TraderInfo { Unlocked = true, LoyaltyLevel = 2 },
                [new MongoId(lockedTraderId)] = new TraderInfo { Unlocked = false, LoyaltyLevel = 1 },
            },
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(stashRootId),
                SortingTable = new MongoId(sortingRootId),
                Equipment = new MongoId(equipmentRootId),
                HideoutAreaStashes = new Dictionary<string, MongoId>
                {
                    [nameof(HideoutAreas.WeaponStand)] = new MongoId(weaponStandRootId),
                },
                Items =
                [
                    new SptItem { Id = new MongoId(stashRootId), Template = new MongoId("566abbc34bdc2d92178b4576") },
                    new SptItem { Id = new MongoId(sortingRootId), Template = new MongoId("602543c13fee350cd564d032") },
                    new SptItem { Id = new MongoId(equipmentRootId), Template = new MongoId("55d7217a4bdc2d86028b456d") },
                    new SptItem { Id = new MongoId(weaponStandRootId), Template = new MongoId("64381b582bb1c50236000001") },
                    new SptItem { Id = new MongoId(junkboxId), Template = new MongoId("5b7c710788a4506dec015957"), ParentId = stashRootId, SlotId = "hideout" },
                    // 2 in Junkbox (inside Stash) + 1 in SortingTable = 3 spendable
                    new SptItem { Id = new MongoId("650000000000000000000010"), Template = new MongoId(materialTpl), ParentId = junkboxId, SlotId = "main", Upd = new Upd { StackObjectsCount = 2 } },
                    new SptItem { Id = new MongoId("650000000000000000000011"), Template = new MongoId(materialTpl), ParentId = sortingRootId, SlotId = "main", Upd = new Upd { StackObjectsCount = 1 } },
                    // 5 worn on Equipment + 4 on WeaponStand -> must be EXCLUDED from spendable Hideout totals!
                    new SptItem { Id = new MongoId("650000000000000000000012"), Template = new MongoId(materialTpl), ParentId = equipmentRootId, SlotId = "Backpack", Upd = new Upd { StackObjectsCount = 5 } },
                    new SptItem { Id = new MongoId("650000000000000000000013"), Template = new MongoId(materialTpl), ParentId = weaponStandRootId, SlotId = "main", Upd = new Upd { StackObjectsCount = 4 } },
                ],
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea
                    {
                        Type = HideoutAreas.Generator,
                        Level = 1,
                        Active = false,
                        Slots =
                        [
                            new HideoutSlot
                            {
                                LocationIndex = 0,
                                Items =
                                [
                                    new HideoutItem
                                    {
                                        Id = new MongoId("650000000000000000000020"),
                                        Template = new MongoId("5d1b36a186f7742523398433"),
                                        Upd = new Upd { Resource = new UpdResource { Value = 0d } },
                                    },
                                ],
                            },
                        ],
                    },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 0 },
                    new BotHideoutArea { Type = HideoutAreas.Library, Level = 0 },
                ],
                Production = new Dictionary<MongoId, Production?>
                {
                    // Paused because Generator is off/empty AND Interrupted = true; started 5h ago, 1200s progress out of 3600s -> 2400s left, NOT ready!
                    [new MongoId(pausedCraftId)] = new Production
                    {
                        RecipeId = new MongoId(pausedCraftId),
                        StartTimestamp = nowUnix - 18000,
                        ProductionTime = 3600,
                        Progress = 1200,
                        Interrupted = true,
                        InProgress = true,
                        SptIsComplete = false,
                        SptRequiredTools =
                        [
                            new SptItem
                            {
                                Id = new MongoId("650000000000000000000030"),
                                Template = new MongoId(toolInCraftTpl),
                                Upd = new Upd { StackObjectsCount = 1 },
                            },
                        ],
                    },
                    // Scav Case continues running even when Generator is off (Progress accumulated up to SptUpdateLastRunTimestamp)
                    [new MongoId(scavCraftId)] = new Production
                    {
                        RecipeId = new MongoId(scavCraftId),
                        StartTimestamp = nowUnix - 500,
                        ProductionTime = 5400,
                        Progress = 400,
                        Interrupted = false,
                        InProgress = true,
                        SptIsComplete = false,
                        SptIsScavCase = true,
                    },
                },
                SptUpdateLastRunTimestamp = nowUnix - 100,
            },
        };

        var jsonUtil = CreateJsonUtil();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var saveServer = new SaveServer(null!, [], null!, null!, null!, null!, TestLoggerFactory.Create<SaveServer>(), null!);
        saveServer.AddProfile(new SptProfile
        {
            ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
            CharacterData = new Characters { PmcData = pmc },
        });
        var profileHelper = new ProfileHelper(TestLoggerFactory.Create<ProfileHelper>(), null!, null!, null!, saveServer, null!, new TimeUtil(), null!, null!);
        var profileResolver = new SelectedPmcProfileResolver(new ProfileSelectionService(profileHelper, new ActiveProfileTracker(null!), new SelectedProfileStore(logger)));

        var globalDict = new GlobalLocaleDictionary
        {
            [$"{doneTaskId} name"] = "Gunsmith - Part 5",
            [$"{unlockedTraderId} Nickname"] = "Mechanic",
            [$"{lockedTraderId} Nickname"] = "Jaeger",
            ["hideout_area_10_name"] = "Workbench",
            ["hideout_area_13_name"] = "Library",
            ["hideout_area_14_name"] = "Scav Case",
        };
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => globalDict, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var templateTable = (TemplateTable)RuntimeHelpers.GetUninitializedObject(typeof(TemplateTable));
        typeof(TemplateTable).GetProperty(nameof(TemplateTable.Items))!.SetValue(templateTable, new Dictionary<MongoId, TemplateItem>());
        var itemCatalog = new SptItemTemplateCatalog(templateTable);
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var display = new SptDisplayNameResolver(
            localeCatalog,
            new TaskLocaleTextResolver(localeCatalog),
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        var provider = new ProfileHideoutProgressSnapshotProvider(
            profileResolver,
            new HideoutCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            display,
            new FirInventoryCounter(),
            new SkillDisplayNameResolver(display),
            new RaidBoardSnapshotCache(),
            new HideoutProductionCatalogFileService(hideout, jsonUtil));

        var response = provider.Build(profileId);

        // 1) Spendable material scope excludes Equipment + WeaponStand, counts Stash + SortingTable (= 3)
        var workbench = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Workbench);
        var matReq = Assert.Single(workbench.NextStage!.Requirements, r => r.Kind == "Item");
        Assert.Equal(3, matReq.Current);
        Assert.True(matReq.IsMet);

        // 2) TaskComplete & TraderUnlock gates
        var doneTaskReq = Assert.Single(workbench.NextStage.Requirements, r => r.Kind == "TaskComplete");
        Assert.True(doneTaskReq.IsMet);
        Assert.Equal("Gunsmith - Part 5", doneTaskReq.Display);
        var metTraderReq = Assert.Single(workbench.NextStage.Requirements, r => r.Kind == "TraderUnlock");
        Assert.True(metTraderReq.IsMet);
        Assert.Equal("Mechanic", metTraderReq.Display);
        Assert.True(workbench.CanUpgradeNow);

        var library = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Library);
        var missingTaskReq = Assert.Single(library.NextStage!.Requirements, r => r.Kind == "TaskComplete");
        Assert.False(missingTaskReq.IsMet);
        Assert.Equal(missingTaskId, missingTaskReq.Display);
        var unmetTraderReq = Assert.Single(library.NextStage.Requirements, r => r.Kind == "TraderUnlock");
        Assert.False(unmetTraderReq.IsMet);
        Assert.Equal("Jaeger", unmetTraderReq.Display);

        // 3) Task-unlocked craft recipe + SptRequiredTools owned count
        Assert.NotNull(response.CraftRecipes);
        Assert.DoesNotContain(response.CraftRecipes!, r => r.RecipeId == stillLockedRecipeId);
        var unlockedRecipe = Assert.Single(response.CraftRecipes!, r => r.RecipeId == unlockedRecipeId);
        Assert.True(unlockedRecipe.IsLocked);
        Assert.True(unlockedRecipe.IsUnlocked);
        Assert.Equal([doneTaskId], unlockedRecipe.RequiredTaskIds);

        var toolIng = Assert.Single(unlockedRecipe.Ingredients, i => i.IsTool);
        Assert.Equal(1, toolIng.InStashCount);
        Assert.Equal(1, toolIng.InActiveCraftCount);

        var matIng = Assert.Single(unlockedRecipe.Ingredients, i => !i.IsTool);
        Assert.Equal(3, matIng.InStashCount);

        // 4) Paused active craft exposes IsPaused = true, IsReadyToCollect = false, RemainingSeconds = 2400, CompleteTimeUnix = null
        var activePaused = Assert.Single(response.ActiveCrafts!, c => c.RecipeId == pausedCraftId);
        Assert.True(activePaused.IsPaused);
        Assert.False(activePaused.IsReadyToCollect);
        Assert.Null(activePaused.CompleteTimeUnix);
        Assert.Equal(2400, activePaused.RemainingSeconds);

        // 5) Scav Case ignores generator off and applies Progress to CompleteTimeUnix
        var activeScav = Assert.Single(response.ActiveCrafts!, c => c.RecipeId == scavCraftId);
        Assert.False(activeScav.IsPaused);
        Assert.False(activeScav.IsReadyToCollect);
        Assert.Null(activeScav.RemainingSeconds);
        Assert.Equal((nowUnix - 100) + (5400 - 400), activeScav.CompleteTimeUnix);
    }

    private static HideoutArea CreateArea(HideoutAreas type, params StageRequirement[] requirements)
        => new()
        {
            Id = new MongoId($"{((int)type + 100):x24}"),
            Type = type,
            Requirements = [],
            CraftGivesExperience = false,
            DisplayLevel = true,
            EnableAreaRequirements = false,
            IsEnabled = true,
            IsTakeFromSlotLocked = false,
            NeedsFuel = false,
            Stages = new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(requirements: requirements)
            }
        };

    private static Stage CreateStage(int constructionTime = 0, params StageRequirement[] requirements)
        => new()
        {
            Description = string.Empty,
            Requirements = [.. requirements],
            AutoUpgrade = false,
            Bonuses = [],
            ConstructionTime = constructionTime,
            Container = default,
            DisplayInterface = true,
            Improvements = [],
            Slots = 0
        };

    private static HideoutProduction CreateRecipe(
        string id,
        HideoutAreas areaType,
        string endProductTpl,
        int count = 1,
        int productionTime = 0,
        bool continuous = false,
        bool locked = false,
        List<Requirement>? requirements = null)
        => new()
        {
            Id = new MongoId(id),
            AreaType = areaType,
            Requirements = requirements ?? [],
            EndProduct = new MongoId(endProductTpl),
            Count = count,
            ProductionTime = productionTime,
            Continuous = continuous,
            Locked = locked,
            IsCodeProduction = false,
            IsEncoded = false,
            NeedFuelForAllProductionTime = false,
            ProductionLimitCount = 0
        };

    private static int ReadInt(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.GetInt32();
            }
        }

        throw new Xunit.Sdk.XunitException($"Property '{propertyName}' was not present.");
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
            LeagueRanks = []
        };

    private static HideoutTable CreateHideoutTable()
        => new()
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData
            {
                Recipes = [],
                ScavRecipes = [],
                CultistRecipes = []
            },
            Settings = null!,
            Qte = []
        };
}
