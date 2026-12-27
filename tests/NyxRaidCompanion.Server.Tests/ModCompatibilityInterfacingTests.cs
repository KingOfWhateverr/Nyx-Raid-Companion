using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ModCompatibilityInterfacingTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string TargetItemTpl = "590c2e1186f77425357b6124";
    private const string RecipeAId = "680000000000000000000001";
    private const string RecipeBId = "680000000000000000000002";
    private const string UnlockTaskId = "680000000000000000000099";

    private static HideoutProduction CreateProduction(
        string id,
        HideoutAreas areaType,
        string endProductTpl,
        int count,
        int productionTime,
        bool locked = false,
        List<Requirement>? requirements = null,
        bool needFuelForAllProductionTime = false)
        => Activator.CreateInstance<HideoutProduction>() with
        {
            Id = new MongoId(id),
            AreaType = areaType,
            EndProduct = new MongoId(endProductTpl),
            Count = count,
            ProductionTime = productionTime,
            Locked = locked,
            Requirements = requirements ?? [],
            IsEncoded = false,
            NeedFuelForAllProductionTime = needFuelForAllProductionTime,
            Continuous = false,
            ProductionLimitCount = 0,
            IsCodeProduction = false,
        };

    private static HideoutTable CreateHideoutTable(List<HideoutProduction> recipes)
        => Activator.CreateInstance<HideoutTable>() with
        {
            Production = Activator.CreateInstance<HideoutProductionData>() with
            {
                Recipes = recipes,
                ScavRecipes = [],
                CultistRecipes = [],
            },
            Areas = [],
            CustomAreas = [],
            Settings = Activator.CreateInstance<HideoutSettingsBase>(),
            Customisation = Activator.CreateInstance<HideoutCustomisation>(),
            Qte = [],
        };

    private static Trader CreateTrader(string traderId, TraderAssort assort)
        => Activator.CreateInstance<Trader>() with
        {
            Base = Activator.CreateInstance<TraderBase>() with { Id = new MongoId(traderId) },
            Assort = assort,
            Dialogue = new Dictionary<string, List<string>?>(),
            QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>(),
        };

    [Fact]
    public void HcmProfileOverridesIsolateProfilesAndDetectLiveListSwaps()
    {
        var baseRecipe = CreateProduction(RecipeAId, HideoutAreas.Workbench, TargetItemTpl, count: 1, productionTime: 3600);
        var hideout = CreateHideoutTable([baseRecipe]);

        var profileAListV1 = new List<HideoutProduction>
        {
            CreateProduction(
                RecipeBId,
                HideoutAreas.Workbench,
                TargetItemTpl,
                count: 3,
                productionTime: 900,
                locked: true,
                requirements:
                [
                    Activator.CreateInstance<Requirement>() with
                    {
                        Type = "QuestComplete",
                        QuestId = UnlockTaskId,
                    },
                ]),
        };

        const string profileA = "6b2b15a26c99d9438c35458d";
        const string profileB = "6b2b15a26c99d9438c35458e";
        IReadOnlyList<HideoutProduction>? currentProfileARecipes = profileAListV1;

        var hcmReader = new HcmProfileScopeReader(id =>
            string.Equals(id, profileA, StringComparison.OrdinalIgnoreCase) ? currentProfileARecipes : null);
        var catalog = new HideoutProductionCatalogFileService(hideout, CreateJsonUtil(), hcmReader);

        var loadedA1 = catalog.LoadRecipes(profileA, out var versionA1);
        var loadedB = catalog.LoadRecipes(profileB, out var versionB);

        Assert.Single(loadedA1);
        Assert.Equal(RecipeBId, loadedA1[0].RecipeId);
        Assert.Equal(900, loadedA1[0].ProductionTimeSeconds);
        Assert.Single(loadedB);
        Assert.Equal(RecipeAId, loadedB[0].RecipeId);
        Assert.NotEqual(versionA1, versionB);

        // Simulate a live /hcm Web UI save allocating a new List<HideoutProduction> for profileA.
        currentProfileARecipes = new List<HideoutProduction>
        {
            CreateProduction(RecipeBId, HideoutAreas.Workbench, TargetItemTpl, count: 5, productionTime: 300),
        };

        var loadedA2 = catalog.LoadRecipes(profileA, out var versionA2);
        Assert.NotEqual(versionA1, versionA2);
        Assert.Equal(300, Assert.Single(loadedA2).ProductionTimeSeconds);
        Assert.Equal(5, loadedA2[0].Count);
    }

    [Fact]
    public void HideoutProductionCatalogDetectsInPlaceProductionTimeMutationForTimeGates()
    {
        var recipe = CreateProduction(RecipeAId, HideoutAreas.IntelligenceCenter, TargetItemTpl, count: 1, productionTime: 7200);
        var hideout = CreateHideoutTable([recipe]);

        var catalog = new HideoutProductionCatalogFileService(hideout, CreateJsonUtil());
        var first = catalog.LoadRecipes(out var v1);
        Assert.Equal(7200, Assert.Single(first).ProductionTimeSeconds);

        // TimeGates mutates ProductionTime in-place without changing Recipes reference or count.
        recipe.ProductionTime = 60;
        var second = catalog.LoadRecipes(out var v2);
        Assert.NotEqual(v1, v2);
        Assert.Equal(60, Assert.Single(second).ProductionTimeSeconds);
    }

    [Fact]
    public void HideoutProductionCatalogDetectsInPlaceScavProductionTimeMutation()
    {
        var scavRecipe = Activator.CreateInstance<ScavRecipe>() with
        {
            Id = new MongoId(RecipeBId),
            ProductionTime = 9000,
            Requirements = [],
        };
        var hideout = CreateHideoutTable([]);
        hideout.Production.ScavRecipes = [scavRecipe];

        var catalog = new HideoutProductionCatalogFileService(hideout, CreateJsonUtil());
        var first = catalog.LoadRecipes(out var v1);
        Assert.Equal(9000, Assert.Single(first).ProductionTimeSeconds);

        scavRecipe.ProductionTime = 1800;
        var second = catalog.LoadRecipes(out var v2);
        Assert.NotEqual(v1, v2);
        Assert.Equal(1800, Assert.Single(second).ProductionTimeSeconds);
    }

    [Fact]
    public void VisitApiZoneElementsParseLocationsArrayAndSingleStringAndSkipNonPlayable()
    {
        using var doc = JsonDocument.Parse(
            """
            [
              { "id": "sora_customs_jammer", "type": "placeitem", "locations": ["bigmap"] },
              { "id": "sora_gz_signal", "type": "visit", "locations": ["Sandbox", "Sandbox_start", "Sandbox_high"] },
              { "id": "sora_woods_single", "type": "dialog", "locations": "woods" },
              { "id": "sora_hideout_ignore", "type": "dialog", "locations": ["hideout"] }
            ]
            """);

        var elements = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
        var zoneSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        SptLocationMapSignalCatalog.CollectVisitApiZoneElements(elements, zoneSets);

        Assert.Equal(["bigmap"], zoneSets["sora_customs_jammer"].ToArray());
        Assert.Equal(["sandbox"], zoneSets["sora_gz_signal"].ToArray());
        Assert.Equal(["woods"], zoneSets["sora_woods_single"].ToArray());
        Assert.False(zoneSets.ContainsKey("sora_hideout_ignore"));
    }

    [Fact]
    public void TaskImageResolverSupportsMultiSegmentRoutedPackPathsAndRejectsTraversal()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-visitapi-banner-");
        try
        {
            var bannerPath = IOPath.Combine(tempDir.FullName, "SORA_Banner.png");
            File.WriteAllBytes(bannerPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            const string validTaskId = "690000000000000000000101";
            const string traversalTaskId = "690000000000000000000102";

            var templates = CreateEmptyTemplateTable();
            templates.Quests[new MongoId(validTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(validTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Astral Chapter",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/AstralDivide/SORA_Banner.png",
            };
            templates.Quests[new MongoId(traversalTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(traversalTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Unsafe Path",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/../AstralDivide/SORA_Banner.png",
            };

            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/quest/icon/AstralDivide/SORA_Banner", bannerPath);
            var resolver = new TaskImageResolver(templates, imageRoutes, new FileUtil());

            Assert.True(resolver.TryGetTaskImageFilePath(validTaskId, out var resolvedPath));
            Assert.Equal(IOPath.GetFullPath(bannerPath), resolvedPath);
            Assert.False(resolver.TryGetTaskImageFilePath(traversalTaskId, out _));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TraderAssortCatalogTracksOutOfStockOffersAndDetectsRestockAndStockChanges()
    {
        var soldOutId = new MongoId("680000000000000000000201");
        var inStockId = new MongoId("680000000000000000000202");

        var soldOutItem = Activator.CreateInstance<Item>() with
        {
            Id = soldOutId,
            Template = new MongoId(TargetItemTpl),
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd { UnlimitedCount = false, StackObjectsCount = 0 },
        };
        var inStockItem = Activator.CreateInstance<Item>() with
        {
            Id = inStockId,
            Template = new MongoId(TargetItemTpl),
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd { UnlimitedCount = false, StackObjectsCount = 3 },
        };

        var traders = new TradersTable();
        traders[new MongoId(PraporId)] = CreateTrader(
            PraporId,
            Activator.CreateInstance<TraderAssort>() with
            {
                NextResupply = 2_000_000_000,
                Items = [soldOutItem],
                BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                {
                    [soldOutId] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 5000 }]],
                },
                LoyalLevelItems = new Dictionary<MongoId, int> { [soldOutId] = 1 },
            });
        traders[new MongoId(TherapistId)] = CreateTrader(
            TherapistId,
            Activator.CreateInstance<TraderAssort>() with
            {
                NextResupply = 2_000_003_600,
                Items = [inStockItem],
                BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                {
                    [inStockId] = [[new BarterScheme { Template = new MongoId(RoublesTpl), Count = 9000 }]],
                },
                LoyalLevelItems = new Dictionary<MongoId, int> { [inStockId] = 3 },
            });

        var catalog = new SptTraderAssortOfferCatalog(
            traders,
            id => id == PraporId ? "Prapor" : "Therapist",
            _ => "Toolset");

        var offers = catalog.GetOffersByTemplateIds(new HashSet<string> { TargetItemTpl })[TargetItemTpl];
        Assert.Equal(2, offers.Count);
        // In-stock offer must sort ahead of cheaper out-of-stock offer.
        Assert.False(offers[0].IsOutOfStock);
        Assert.Equal(3, offers[0].AvailableStock);
        Assert.Equal(TherapistId, offers[0].TraderId);
        Assert.Equal(3, offers[0].LoyaltyLevel);

        Assert.True(offers[1].IsOutOfStock);
        Assert.Equal(0, offers[1].AvailableStock);
        Assert.Equal(PraporId, offers[1].TraderId);

        var rev1 = catalog.StockRevision;

        // Simulate TraderScarcity restocking a non-earliest trader (Therapist) with a fresh resupply timestamp + LL-1 boon.
        traders[new MongoId(TherapistId)].Assort.NextResupply = 2_000_007_200;
        traders[new MongoId(TherapistId)].Assort.LoyalLevelItems[inStockId] = 2;
        var rev2 = catalog.StockRevision;
        Assert.NotEqual(rev1, rev2);

        var updatedOffers = catalog.GetOffersByTemplateIds(new HashSet<string> { TargetItemTpl })[TargetItemTpl];
        Assert.Equal(2, updatedOffers[0].LoyaltyLevel);
    }

    [Fact]
    public void NorvinskGreenhouseBridgeFiltersSyntheticGymRecipesAndTracksConstructionAndBedLabels()
    {
        const string workOrder1 = "676900000000000000000601";
        const string bedLegacy = "676700000000000000000081";
        const string bedSlot4Boosted = "676700000000000000093021";
        const string propagationId = "676900000000000000000403";
        const string kitchenRecipeId = "676900000000000000000201";

        Assert.True(NorvinskGreenhouseBridge.IsSyntheticGymRecipe((int)HideoutAreas.Gym, workOrder1));
        Assert.True(NorvinskGreenhouseBridge.IsSyntheticGymRecipe((int)HideoutAreas.Gym, bedLegacy));
        Assert.True(NorvinskGreenhouseBridge.IsSyntheticGymRecipe((int)HideoutAreas.Gym, bedSlot4Boosted));
        Assert.True(NorvinskGreenhouseBridge.IsSyntheticGymRecipe((int)HideoutAreas.Gym, propagationId));
        Assert.False(NorvinskGreenhouseBridge.IsSyntheticGymRecipe((int)HideoutAreas.Kitchen, kitchenRecipeId));

        Assert.True(NorvinskGreenhouseBridge.TryFormatActiveStationLabel((int)HideoutAreas.Gym, bedLegacy, out var bed1Label));
        Assert.Equal("Greenhouse — Bed 1", bed1Label);

        Assert.True(NorvinskGreenhouseBridge.TryFormatActiveStationLabel((int)HideoutAreas.Gym, bedSlot4Boosted, out var bed4Label));
        Assert.Equal("Greenhouse — Bed 4", bed4Label);

        Assert.True(NorvinskGreenhouseBridge.TryFormatActiveStationLabel((int)HideoutAreas.Gym, propagationId, out var propLabel));
        Assert.Equal("Greenhouse (Propagation)", propLabel);

        const long nowUnix = 1_750_000_000L;
        var hideoutObj = new
        {
            Areas = new object[]
            {
                new
                {
                    Type = (int)HideoutAreas.Gym,
                    Level = 1,
                    ExtensionData = new Dictionary<string, object>
                    {
                        ["gh10Level"] = 1L,
                        ["gh10Finish"] = nowUnix + 3600L,
                    },
                },
            },
        };

        Assert.True(NorvinskGreenhouseBridge.TryExtractActiveConstructionTimer(hideoutObj, nowUnix, out var timer));
        Assert.NotNull(timer);
        Assert.Equal("Greenhouse Lv.2", timer!.ProductLabel);
        Assert.Equal("Greenhouse", timer.AreaName);
        Assert.Equal(nowUnix + 3600L, timer.CompleteTimeUnix);
        Assert.Equal(14_400, timer.ProductionTimeSeconds);
        Assert.False(timer.IsReadyToCollect);
        Assert.False(timer.IsPaused);
    }

    [Fact]
    public void EnumerateRaidConstraintTemplateIdsCapsMegaExpandedListsForAmqr()
    {
        var normalWeapons = Enumerable.Range(0, 5).Select(i => $"weapon_{i}").ToArray();
        var megaWeapons = Enumerable.Range(0, 60).Select(i => $"mega_weapon_{i}").ToArray();
        var megaSingletonModGroups = Enumerable.Range(0, 40)
            .Select(i => (IReadOnlyList<string>)[$"mod_{i}"])
            .ToArray();
        var normalEquipGroups = new IReadOnlyList<string>[] { ["equip_1", "equip_2"] };

        var normalConstraints = new TaskRaidConstraintsDto(
            WeaponTpls: normalWeapons,
            EquipmentGroups: normalEquipGroups);
        var megaConstraints = new TaskRaidConstraintsDto(
            WeaponTpls: megaWeapons,
            WeaponModGroups: megaSingletonModGroups,
            EquipmentGroups: normalEquipGroups);

        Assert.Equal(7, ProfileRequiredItemInventorySnapshotProvider.EnumerateRaidConstraintTemplateIds(normalConstraints).Count());

        var cappedTpls = ProfileRequiredItemInventorySnapshotProvider.EnumerateRaidConstraintTemplateIds(megaConstraints).ToArray();
        Assert.Equal(["equip_1", "equip_2"], cappedTpls);

        // Null inner groups within the cap must not throw NullReferenceException.
        var withNullInnerGroup = new TaskRaidConstraintsDto(
            WeaponModGroups: [null!, ["mod_valid"]],
            EquipmentGroups: [null!]);
        Assert.Equal(["mod_valid"], ProfileRequiredItemInventorySnapshotProvider.EnumerateRaidConstraintTemplateIds(withNullInnerGroup).ToArray());
    }
}
