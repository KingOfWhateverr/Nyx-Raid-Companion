using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class HideoutProductionProgressTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private static readonly string[] s_eodEditions = ["edge_of_darkness"];

    [Fact]
    public void HideoutSnapshotComputesHalfProgressCraftDeadlinesGeneratorOffSlowdownAndGameVersionRecipeFiltering()
    {
        const string poweredCraftId = "700000000000000000000101";
        const string eodRecipeId = "700000000000000000000102";
        const string universalRecipeId = "700000000000000000000103";

        var hideout = CreateHideoutTable();
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: poweredCraftId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: AmmoTpl,
            count: 1,
            productionTime: 3600d,
            needFuelForAllProductionTime: false));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: eodRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: LedxTpl,
            count: 1,
            productionTime: 1800d,
            requirements:
            [
                new Requirement
                {
                    Type = "GameVersion",
                    ExtensionData = new()
                    {
                        ["gameVersions"] = s_eodEditions,
                    },
                },
            ]));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: universalRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: CarBatteryTpl,
            count: 1,
            productionTime: 1200d));

        var tickNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var jsonUtil = CreateJsonUtil();

        // 1) Standard profile with Generator ON: 50% craft (1800 / 3600s) finishes at tickNow + 1800, NOT ready now,
        //    and EoD-only recipe is excluded.
        var standardPoweredPmc = new PmcData
        {
            Info = new SptInfo
            {
                Nickname = "StandardPmc",
                Side = "Usec",
                Level = 20,
                GameVersion = "standard",
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = true },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1 },
                ],
                SptUpdateLastRunTimestamp = tickNow,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(poweredCraftId)] = new Production
                    {
                        RecipeId = new MongoId(poweredCraftId),
                        StartTimestamp = tickNow - 1800,
                        ProductionTime = 3600,
                        Progress = 1800,
                        NeedFuelForAllProductionTime = false,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };

        using var temp = new TempTestDirectory();
        var standardSnapshot = CreateHideoutProvider(temp, hideout, standardPoweredPmc, ProfileAId, "standard", jsonUtil)
            .Build(ProfileAId);

        var activePowered = Assert.Single(standardSnapshot.ActiveCrafts!);
        Assert.Equal(tickNow + 1800, activePowered.CompleteTimeUnix);
        Assert.False(activePowered.IsReadyToCollect);
        Assert.False(activePowered.IsPaused);
        Assert.Null(activePowered.RemainingSeconds);

        Assert.NotNull(standardSnapshot.CraftRecipes);
        Assert.DoesNotContain(standardSnapshot.CraftRecipes!, static r => r.RecipeId == eodRecipeId);
        Assert.Contains(standardSnapshot.CraftRecipes!, static r => r.RecipeId == universalRecipeId);

        // 2) EoD profile with Generator OFF + NeedFuelForAllProductionTime = false:
        //    slows remaining 1800s by 0.07 (Ceiling(1800 / 0.07) == 25715s), NOT paused, NOT ready early,
        //    and EoD-only recipe IS included.
        var eodUnpoweredPmc = new PmcData
        {
            Info = new SptInfo
            {
                Nickname = "EodPmc",
                Side = "Bear",
                Level = 35,
                GameVersion = "edge_of_darkness",
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 1, Active = false },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1 },
                ],
                SptUpdateLastRunTimestamp = tickNow,
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(poweredCraftId)] = new Production
                    {
                        RecipeId = new MongoId(poweredCraftId),
                        StartTimestamp = tickNow - 1800,
                        ProductionTime = 3600,
                        Progress = 1800,
                        NeedFuelForAllProductionTime = false,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                },
            },
        };

        var eodSnapshot = CreateHideoutProvider(temp, hideout, eodUnpoweredPmc, ProfileBId, "edge_of_darkness", jsonUtil)
            .Build(ProfileBId);

        var activeSlowed = Assert.Single(eodSnapshot.ActiveCrafts!);
        var expectedSlowedRemaining = (long)Math.Ceiling(1800d / 0.07d);
        Assert.Equal(25715L, expectedSlowedRemaining);
        Assert.Equal(tickNow + expectedSlowedRemaining, activeSlowed.CompleteTimeUnix);
        Assert.False(activeSlowed.IsReadyToCollect);
        Assert.False(activeSlowed.IsPaused);
        Assert.Null(activeSlowed.RemainingSeconds);

        Assert.NotNull(eodSnapshot.CraftRecipes);
        Assert.Contains(eodSnapshot.CraftRecipes!, static r => r.RecipeId == eodRecipeId);
    }

    private static ProfileHideoutProgressSnapshotProvider CreateHideoutProvider(
        TempTestDirectory temp,
        HideoutTable hideout,
        PmcData pmc,
        string profileId,
        string edition,
        JsonUtil jsonUtil)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var sptProfile = new SptProfile
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(profileId),
                Edition = edition,
            },
            CharacterData = new Characters { PmcData = pmc },
        };
        var profileResolver = CreateProfileResolver(out var saveServer, logger, temp.FilePath($"{Guid.NewGuid():N}.json"), sptProfile);

        var globalDict = new GlobalLocaleDictionary
        {
            ["hideout_area_10_name"] = "Workbench",
            [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{CarBatteryTpl} Name"] = "Car battery",
        };
        var (localeCatalog, display) = CreateLocalizationStack(globalDict);

        return new ProfileHideoutProgressSnapshotProvider(
            profileResolver,
            new HideoutCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            display,
            new FirInventoryCounter(),
            new SkillDisplayNameResolver(display),
            new RaidBoardSnapshotCache(),
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            taskIndexProvider: null,
            saveServer: saveServer);
    }
}
