using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

public sealed class HideoutProductionSettingsTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";

    [Fact]
    public void HideoutProductionCatalogPreservesCustomSpeedWithoutFuelGpuBoostAndProductionLimitCount()
    {
        // HideoutProductionCatalogFileService preserves GeneratorSpeedWithoutFuel = 0 and 1.5,
        // and exposes GpuBoostRate and ProductionLimitCount.
        var jsonUtil = CreateJsonUtil();

        var zeroSpeedHideout = CreateHideoutTable(new HideoutSettingsBase
        {
            GeneratorSpeedWithoutFuel = 0d,
            GpuBoostRate = 0.125d,
        });
        var btcRecipe = CreateRecipe(
            id: "5d5c205bd582a50d042a3c0e",
            areaType: HideoutAreas.BitcoinFarm,
            endProductTpl: "59faff1d86f7746c51718c9c",
            productionTime: 36000d);
        btcRecipe.Continuous = true;
        btcRecipe.ProductionLimitCount = 5;
        zeroSpeedHideout.Production!.Recipes!.Add(btcRecipe);

        var zeroCatalog = new HideoutProductionCatalogFileService(zeroSpeedHideout, jsonUtil);
        Assert.Equal(0d, zeroCatalog.GeneratorSpeedWithoutFuel);
        Assert.Equal(0.125d, zeroCatalog.GpuBoostRate);
        var loaded = Assert.Single(zeroCatalog.LoadRecipes(out _));
        Assert.Equal(5, loaded.ProductionLimitCount);

        var boostedHideout = CreateHideoutTable(new HideoutSettingsBase { GeneratorSpeedWithoutFuel = 1.5d });
        var boostedCatalog = new HideoutProductionCatalogFileService(boostedHideout, jsonUtil);
        Assert.Equal(1.5d, boostedCatalog.GeneratorSpeedWithoutFuel);
    }

    private const string btcRecipeId = "5d5c205bd582a50d042a3c0e";
    private const string waterRecipeId = "5d5589c1f934db045e6c5492";
    private const string btcTpl = "59faff1d86f7746c51718c9c";
    private const string waterTpl = "5d1b33a686f7742523398398";

    [Fact]
    public void GeneratorShutdownOnlyPausesPoweredCrafts()
    {
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        const HideoutAreas lavatoryArea = (HideoutAreas)2;
        const string lavatoryCraftId = "700000000000000000000601";
        const string electricCraftId = "700000000000000000000602";
        var jsonUtil = CreateJsonUtil();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var offHideout = CreateHideoutTable(new HideoutSettingsBase { GeneratorSpeedWithoutFuel = 0d, GpuBoostRate = 0.5d });
        offHideout.Areas!.Add(new HideoutArea
        {
            IsTakeFromSlotLocked = default!,
            CraftGivesExperience = default!,
            DisplayLevel = default!,
            EnableAreaRequirements = default!,
            Id = new MongoId("600000000000000000000601"),
            Type = lavatoryArea,
            NeedsFuel = false,
            IsEnabled = true,
            Requirements = [],
            Stages = new Dictionary<string, Stage> { ["0"] = Activator.CreateInstance<Stage>() with { Requirements = [] }, ["1"] = Activator.CreateInstance<Stage>() with { Requirements = [] } },
        });
        offHideout.Areas.Add(new HideoutArea
        {
            IsTakeFromSlotLocked = default!,
            CraftGivesExperience = default!,
            DisplayLevel = default!,
            EnableAreaRequirements = default!,
            Id = new MongoId("600000000000000000000602"),
            Type = HideoutAreas.Workbench,
            NeedsFuel = true,
            IsEnabled = true,
            Requirements = [],
            Stages = new Dictionary<string, Stage> { ["0"] = Activator.CreateInstance<Stage>() with { Requirements = [] }, ["1"] = Activator.CreateInstance<Stage>() with { Requirements = [] } },
        });
        offHideout.Areas.Add(new HideoutArea
        {
            IsTakeFromSlotLocked = default!,
            CraftGivesExperience = default!,
            DisplayLevel = default!,
            EnableAreaRequirements = default!,
            Id = new MongoId("600000000000000000000603"),
            Type = HideoutAreas.Security,
            NeedsFuel = false,
            IsEnabled = true,
            Requirements = [],
            Stages = new Dictionary<string, Stage>
            {
                ["0"] = Activator.CreateInstance<Stage>() with { Requirements = [] },
                ["1"] = Activator.CreateInstance<Stage>() with { Requirements = [] },
            },
        });
        offHideout.Production!.Recipes!.Add(CreateRecipe(lavatoryCraftId, lavatoryArea, SalewaTpl, productionTime: 1000d));
        offHideout.Production.Recipes.Add(CreateRecipe(electricCraftId, HideoutAreas.Workbench, AmmoTpl, productionTime: 1000d));
        var btcRecipe = CreateRecipe(btcRecipeId, HideoutAreas.BitcoinFarm, btcTpl, productionTime: 3600d);
        btcRecipe.Continuous = true;
        btcRecipe.ProductionLimitCount = 3;
        offHideout.Production.Recipes.Add(btcRecipe);

        var offPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "HideoutTester", Side = "Usec", Level = 20, GameVersion = "standard" },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = false, Slots = [] },
                    new BotHideoutArea { Type = lavatoryArea, Level = 1 },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1 },
                    new BotHideoutArea { Type = HideoutAreas.Security, Level = 0 },
                    new BotHideoutArea
                    {
                        Type = HideoutAreas.BitcoinFarm,
                        Level = 1,
                        Slots = [new HideoutSlot { Items = [new HideoutItem { Id = new MongoId("660000000000000000000611"), Template = new MongoId("57347ca924597744596b4e71") }] }],
                    },
                ],
                SptUpdateLastRunTimestamp = nowUnix,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(lavatoryCraftId)] = new Production
                    {
                        RecipeId = new MongoId(lavatoryCraftId),
                        StartTimestamp = nowUnix - 400,
                        ProductionTime = 1000,
                        Progress = 400,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                    [new MongoId(electricCraftId)] = new Production
                    {
                        RecipeId = new MongoId(electricCraftId),
                        StartTimestamp = nowUnix - 400,
                        ProductionTime = 1000,
                        Progress = 400,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                    [new MongoId(btcRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(btcRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 72000, // stale save value; live BitcoinTime (3600) must win
                        Progress = 600,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };

        using var temp = new TempTestDirectory();
        var offSnap = CreateHideoutProvider(temp, offHideout, offPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var securityArea = Assert.Single(offSnap.Areas, static a => a.Type == (int)HideoutAreas.Security);
        Assert.True(securityArea.CanUpgradeNow);

        var offCrafts = offSnap.ActiveCrafts!.ToDictionary(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase);
        Assert.False(offCrafts[lavatoryCraftId].IsPaused);
        Assert.Equal(nowUnix + 600L, offCrafts[lavatoryCraftId].CompleteTimeUnix);
        Assert.True(offCrafts[electricCraftId].IsPaused);
        Assert.True(offCrafts[btcRecipeId].IsPaused);

    }

    private static (HideoutTable Hideout, List<HideoutSlot> Gpus, HideoutSlot Fuel) CreatePoweredFarm()
    {
        var onHideout = CreateHideoutTable(new HideoutSettingsBase { GeneratorSpeedWithoutFuel = 0.07d, GpuBoostRate = 0.5d });
        var btcRecipeOn = CreateRecipe(btcRecipeId, HideoutAreas.BitcoinFarm, btcTpl, productionTime: 3600d);
        btcRecipeOn.Continuous = true;
        btcRecipeOn.ProductionLimitCount = 3;
        onHideout.Production!.Recipes!.Add(btcRecipeOn);
        var waterRecipeOn = CreateRecipe(waterRecipeId, HideoutAreas.WaterCollector, waterTpl, productionTime: 18000d);
        waterRecipeOn.Continuous = true;
        onHideout.Production.Recipes.Add(waterRecipeOn);

        var gpuSlots = new List<HideoutSlot>
        {
            new() { Items = [new HideoutItem { Id = new MongoId("660000000000000000000621"), Template = new MongoId("57347ca924597744596b4e71") }] },
            new() { Items = [new HideoutItem { Id = new MongoId("660000000000000000000622"), Template = new MongoId("57347ca924597744596b4e71") }] },
            new() { Items = [new HideoutItem { Id = new MongoId("660000000000000000000623"), Template = new MongoId("57347ca924597744596b4e71") }] },
        };
        var fuelSlot = new HideoutSlot
        {
            Items = [new HideoutItem { Id = new MongoId("660000000000000000000620"), Template = new MongoId("5d1b371186f774253763a656"), Upd = new Upd { Resource = new UpdResource { Value = 50d } } }],
        };

        return (onHideout, gpuSlots, fuelSlot);
    }

    [Fact]
    public void GpuBoostChangesDeadlineAndWaterRequiresFilter()
    {
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        var jsonUtil = CreateJsonUtil();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var temp = new TempTestDirectory();
        var (onHideout, gpuSlots, fuelSlot) = CreatePoweredFarm();
        var onPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "FarmTester", Side = "Usec", Level = 30, GameVersion = "standard" },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = true, Slots = [fuelSlot] },
                    new BotHideoutArea { Type = HideoutAreas.BitcoinFarm, Level = 1, Slots = gpuSlots },
                    new BotHideoutArea { Type = HideoutAreas.WaterCollector, Level = 3, Slots = [] },
                ],
                SptUpdateLastRunTimestamp = nowUnix,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(btcRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(btcRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 99999,
                        Progress = 600,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [new SptItem { Id = new MongoId("660000000000000000000631"), Template = new MongoId(btcTpl) }],
                    },
                    [new MongoId(waterRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(waterRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 18000,
                        Progress = 600,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };

        var onSnap = CreateHideoutProvider(temp, onHideout, onPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var onCrafts = onSnap.ActiveCrafts!.ToDictionary(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase);

        var btcActive = onCrafts[btcRecipeId];
        Assert.False(btcActive.IsPaused);
        Assert.Equal(nowUnix + 1500L, btcActive.CompleteTimeUnix);
        Assert.True(btcActive.IsReadyToCollect);
        Assert.Equal(1, btcActive.Count);

        Assert.True(onCrafts[waterRecipeId].IsPaused);
    }

    [Fact]
    public void BitcoinFarmPausesWithoutGraphicsCards()
    {
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        var jsonUtil = CreateJsonUtil();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var temp = new TempTestDirectory();
        var (onHideout, _, fuelSlot) = CreatePoweredFarm();
        var zeroGpuPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "ZeroGpu", Side = "Usec", Level = 30, GameVersion = "standard" },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = true, Slots = [fuelSlot] },
                    new BotHideoutArea { Type = HideoutAreas.BitcoinFarm, Level = 1, Slots = [] },
                ],
                SptUpdateLastRunTimestamp = nowUnix,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(btcRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(btcRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 3600,
                        Progress = 600,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };
        var zeroGpuSnap = CreateHideoutProvider(temp, onHideout, zeroGpuPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        Assert.True(Assert.Single(zeroGpuSnap.ActiveCrafts!).IsPaused);
    }

    [Fact]
    public void FullBitcoinBufferPausesProductionUntilCollected()
    {
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        var jsonUtil = CreateJsonUtil();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var temp = new TempTestDirectory();
        var (onHideout, gpuSlots, fuelSlot) = CreatePoweredFarm();
        var fullBufferPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "FullBtc", Side = "Usec", Level = 30, GameVersion = "standard" },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = true, Slots = [fuelSlot] },
                    new BotHideoutArea { Type = HideoutAreas.BitcoinFarm, Level = 1, Slots = gpuSlots },
                ],
                SptUpdateLastRunTimestamp = nowUnix,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(btcRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(btcRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 3600,
                        Progress = 600,
                        InProgress = true,
                        SptIsComplete = false,
                        Products =
                        [
                            new SptItem { Id = new MongoId("660000000000000000000641"), Template = new MongoId(btcTpl) },
                            new SptItem { Id = new MongoId("660000000000000000000642"), Template = new MongoId(btcTpl) },
                            new SptItem { Id = new MongoId("660000000000000000000643"), Template = new MongoId(btcTpl) },
                        ],
                    },
                },
            },
        };
        var fullBufferSnap = CreateHideoutProvider(temp, onHideout, fullBufferPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var fullBtc = Assert.Single(fullBufferSnap.ActiveCrafts!);
        Assert.True(fullBtc.IsPaused);
        Assert.True(fullBtc.IsReadyToCollect);
        Assert.Equal(3, fullBtc.Count);
    }
}
