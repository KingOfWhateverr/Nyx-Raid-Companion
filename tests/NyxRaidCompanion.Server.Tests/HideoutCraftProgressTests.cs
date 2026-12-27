using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

public sealed class HideoutCraftProgressTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string WeaponAk74Tpl = "5644bd2b4bdc2d3b4c8b4572";
    private const string PistolGripTpl = "5649ade84bdc2d1b2b8b4587";

    [Fact]
    public void ProfileValueReaderFallsThroughNullFirstPropertyAndLevel0GeneratorPausesOrScalesActiveCrafts()
    {
        // (part 1): ProfileValueReader.GetObject falls through null first property to non-null second property.
        var probe = new DualFuelPropertyProbe
        {
            NeedFuelForAllProductionTime = null,
            needFuelForAllProductionTime = true,
        };
        var rawValue = ProfileValueReader.GetObject(
            probe,
            "NeedFuelForAllProductionTime",
            "needFuelForAllProductionTime");
        Assert.Equal(true, rawValue);
        Assert.True(ProfileValueReader.TryGetBool(
            probe,
            "NeedFuelForAllProductionTime",
            "needFuelForAllProductionTime"));

        // (part 2): Level-0 unbuilt Generator (Active = true, Level = 0, Slots = []) is treated as unpowered
        // (IsGeneratorPowered == false), pausing needFuelForAllProductionTime == true crafts and scaling
        // needFuelForAllProductionTime != true (false and null) crafts by GeneratorSpeedWithoutFuel (0.07).
        const string fuelRequiredCraftId = "700000000000000000000201";
        const string fuelOptionalCraftId = "700000000000000000000202";
        const string fuelNullUnmatchedCraftId = "700000000000000000000203";

        var hideout = CreateHideoutTable();
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: fuelRequiredCraftId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: AmmoTpl,
            productionTime: 3600d,
            needFuelForAllProductionTime: true));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: fuelOptionalCraftId,
            areaType: HideoutAreas.MedStation,
            endProductTpl: SalewaTpl,
            productionTime: 3600d,
            needFuelForAllProductionTime: false));

        var tickNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pmc = new PmcData
        {
            Info = new SptInfo
            {
                Nickname = "FreshWipe",
                Side = "Usec",
                Level = 5,
                GameVersion = "standard",
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea
                    {
                        Type = HideoutAreas.Generator,
                        Level = 0,
                        Active = true,
                        Slots = [],
                    },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1 },
                    new BotHideoutArea { Type = HideoutAreas.MedStation, Level = 1 },
                ],
                SptUpdateLastRunTimestamp = tickNow,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(fuelRequiredCraftId)] = new Production
                    {
                        RecipeId = new MongoId(fuelRequiredCraftId),
                        StartTimestamp = tickNow - 1800,
                        ProductionTime = 3600,
                        Progress = 1800,
                        NeedFuelForAllProductionTime = true,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                    [new MongoId(fuelOptionalCraftId)] = new Production
                    {
                        RecipeId = new MongoId(fuelOptionalCraftId),
                        StartTimestamp = tickNow - 1800,
                        ProductionTime = 3600,
                        Progress = 1800,
                        NeedFuelForAllProductionTime = false,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                    [new MongoId(fuelNullUnmatchedCraftId)] = new Production
                    {
                        RecipeId = new MongoId(fuelNullUnmatchedCraftId),
                        StartTimestamp = tickNow - 1800,
                        ProductionTime = 3600,
                        Progress = 1800,
                        NeedFuelForAllProductionTime = null,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };

        using var temp = new TempTestDirectory();
        var snapshot = CreateHideoutProvider(temp, hideout, pmc, ProfileAId, "standard", CreateJsonUtil())
            .Build(ProfileAId);

        Assert.NotNull(snapshot.ActiveCrafts);
        var craftsById = snapshot.ActiveCrafts!.ToDictionary(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, craftsById.Count);

        var pausedCraft = craftsById[fuelRequiredCraftId];
        Assert.True(pausedCraft.IsPaused);
        Assert.Equal(1800, pausedCraft.RemainingSeconds);
        Assert.Null(pausedCraft.CompleteTimeUnix);
        Assert.False(pausedCraft.IsReadyToCollect);

        var expectedSlowedRemaining = (long)Math.Ceiling(1800d / 0.07d);
        Assert.Equal(25715L, expectedSlowedRemaining);

        var falseFuelCraft = craftsById[fuelOptionalCraftId];
        Assert.False(falseFuelCraft.IsPaused);
        Assert.Null(falseFuelCraft.RemainingSeconds);
        Assert.Equal(tickNow + expectedSlowedRemaining, falseFuelCraft.CompleteTimeUnix);
        Assert.False(falseFuelCraft.IsReadyToCollect);

        var nullFuelCraft = craftsById[fuelNullUnmatchedCraftId];
        Assert.False(nullFuelCraft.IsPaused);
        Assert.Null(nullFuelCraft.RemainingSeconds);
        Assert.Equal(tickNow + expectedSlowedRemaining, nullFuelCraft.CompleteTimeUnix);
        Assert.False(nullFuelCraft.IsReadyToCollect);
    }

    [Fact]
    public void FunctionalWeaponCraftIngredientExcludesStrippedReceiverUpdatesHideoutVersionAndCompletedCraftAddsProductionTime()
    {
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        const string functionalRecipeId = "700000000000000000000301";
        const string finishedCraftId = "700000000000000000000302";
        const string stashRoot = "660000000000000000000001";
        const string strippedWeaponId = "660000000000000000000101";
        const string completeWeaponId = "660000000000000000000102";
        const string completeGripId = "660000000000000000000103";
        const string secondGripId = "660000000000000000000104";

        var jsonUtil = CreateJsonUtil();
        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(WeaponAk74Tpl)] = new TemplateItem
        {
            Id = new MongoId(WeaponAk74Tpl),
            Type = "Item",
            Properties = new TemplateItemProperties
            {
                Slots =
                [
                    new Slot
                    {
                        Id = default!,
                        Parent = default!,
                        Name = "mod_pistol_grip",
                        Required = true,
                        Properties = new SlotProperties
                        {
                            Filters =
                            [
                                new SlotFilter
                                {
                                    Filter = [new MongoId(PistolGripTpl)],
                                },
                            ],
                        },
                    },
                ],
            },
        };
        templates.Items[new MongoId(PistolGripTpl)] = new TemplateItem
        {
            Id = new MongoId(PistolGripTpl),
            Type = "Item",
            Properties = new TemplateItemProperties(),
        };

        var hideout = CreateHideoutTable();
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: functionalRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: LedxTpl,
            productionTime: 1800d,
            requirements:
            [
                new Requirement
                {
                    Type = "Item",
                    TemplateId = new MongoId(WeaponAk74Tpl),
                    Count = 2,
                    IsFunctional = true,
                },
            ]));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: finishedCraftId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: AmmoTpl,
            productionTime: 3600d));

        const long finishedStartUnix = 1_700_000_000L;
        var inventoryItems = new List<SptItem>
        {
            new() { Id = new MongoId(stashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
            // Stripped weapon missing Required == true mod_pistol_grip
            new() { Id = new MongoId(strippedWeaponId), Template = new MongoId(WeaponAk74Tpl), ParentId = stashRoot, SlotId = "hideout" },
            // Complete weapon with mod_pistol_grip attached
            new() { Id = new MongoId(completeWeaponId), Template = new MongoId(WeaponAk74Tpl), ParentId = stashRoot, SlotId = "hideout" },
            new() { Id = new MongoId(completeGripId), Template = new MongoId(PistolGripTpl), ParentId = completeWeaponId, SlotId = "mod_pistol_grip" },
        };

        var pmc = new PmcData
        {
            Info = new SptInfo
            {
                Nickname = "Armorer",
                Side = "Usec",
                Level = 25,
                GameVersion = "standard",
            },
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(stashRoot),
                Items = inventoryItems,
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = true },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1 },
                ],
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(finishedCraftId)] = new Production
                    {
                        RecipeId = new MongoId(finishedCraftId),
                        StartTimestamp = finishedStartUnix,
                        ProductionTime = 3600,
                        Progress = 3600,
                        InProgress = true,
                        SptIsComplete = true,
                        Products = [],
                    },
                },
            },
        };

        var snapshotCache = new RaidBoardSnapshotCache();
        using var temp = new TempTestDirectory();
        var provider = CreateHideoutProvider(temp, hideout, pmc, ProfileAId, "standard", jsonUtil, templates, snapshotCache);

        // State 1: 1 stripped + 1 complete -> InStashCount == 1
        var snap1 = provider.Build(ProfileAId);
        var v1 = snap1.HideoutVersion;
        var recipe1 = Assert.Single(snap1.CraftRecipes!, static r => r.RecipeId == functionalRecipeId);
        var ingredient1 = Assert.Single(recipe1.Ingredients);
        Assert.Equal(WeaponAk74Tpl, ingredient1.TemplateId);
        Assert.Equal(1, ingredient1.InStashCount);

        // Completed active craft (alreadyFinished, remainingSeconds == 0) computes CompleteTimeUnix = startTimestampUnix + productionTimeSeconds.
        var finishedCraft = Assert.Single(snap1.ActiveCrafts!, static c => c.RecipeId == finishedCraftId);
        Assert.True(finishedCraft.IsReadyToCollect);
        Assert.False(finishedCraft.IsPaused);
        Assert.Equal(finishedStartUnix + 3600L, finishedCraft.CompleteTimeUnix);

        // State 2: Attach vital mod to stripped weapon -> InStashCount == 2 and HideoutVersion changes!
        inventoryItems.Add(new SptItem
        {
            Id = new MongoId(secondGripId),
            Template = new MongoId(PistolGripTpl),
            ParentId = strippedWeaponId,
            SlotId = "mod_pistol_grip",
        });
        snapshotCache.Clear();

        var snap2 = provider.Build(ProfileAId);
        var v2 = snap2.HideoutVersion;
        var recipe2 = Assert.Single(snap2.CraftRecipes!, static r => r.RecipeId == functionalRecipeId);
        Assert.Equal(2, Assert.Single(recipe2.Ingredients).InStashCount);
        Assert.NotEqual(v1, v2);

        // State 3: Remove vital mods from both weapons -> InStashCount == 0 and HideoutVersion changes again!
        inventoryItems.RemoveAll(static i => i.SlotId == "mod_pistol_grip");
        snapshotCache.Clear();

        var snap3 = provider.Build(ProfileAId);
        var v3 = snap3.HideoutVersion;
        var recipe3 = Assert.Single(snap3.CraftRecipes!, static r => r.RecipeId == functionalRecipeId);
        Assert.Equal(0, Assert.Single(recipe3.Ingredients).InStashCount);
        Assert.NotEqual(v2, v3);
        Assert.NotEqual(v1, v3);
    }

    private sealed class DualFuelPropertyProbe
    {
        public bool? NeedFuelForAllProductionTime { get; init; }

        public bool? needFuelForAllProductionTime { get; init; }
    }
}
