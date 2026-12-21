using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SptQuestStatus = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class Wave2ServerRegressionTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string DollarsTpl = "5696686a4bdc2da3298b456a";
    private const string EurosTpl = "569668774bdc2da2298b4568";
    private const string ParacordTpl = "5c12688486f77426843c7d32";
    private const string RedRebelTpl = "5c0126f40db834002a125382";
    private const string Dorm206KeyTpl = "5938603e86f77435642354f4";
    private const string DogTagCategoryNodeTpl = "5448f39d4bdc2d0a728b4568";
    private const string BearDogtagTpl = "59f32bb586f774757e1e8442";
    private const string UsecDogtagTpl = "59f32c3b86f77472a31742f0";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string WeaponAk74Tpl = "5644bd2b4bdc2d3b4c8b4572";
    private const string PistolGripTpl = "5649ade84bdc2d1b2b8b4587";
    private const string PlateCarrierTpl = "64a5363a9923d468a55264f2";
    private const string ArmorPlateTpl = "656f9d5900d62bcd2e02407c";

    private static readonly (string Key, object[] Args)[] s_supplementalPhraseChecks =
    [
        // Synthetic repeatable objectives
        ("repeatable.title_elimination", []),
        ("repeatable.title_completion", []),
        ("repeatable.title_exploration", []),
        ("repeatable.title_pickup", []),
        ("repeatable.eliminate_count", [5, "Scavs"]),
        ("repeatable.eliminate_count_on_map", [5, "Scavs", "Customs"]),
        ("repeatable.eliminate", ["Reshala"]),
        ("repeatable.eliminate_on_map", ["Reshala", "Customs"]),
        ("repeatable.find_item", [3, "Salewa"]),
        ("repeatable.find_item_generic", [3]),
        ("repeatable.handover_item", [2, "LEDX"]),
        ("repeatable.handover_item_generic", [2]),
        ("repeatable.with_found_in_raid", ["Find 2 x Salewa"]),
        ("repeatable.any_location", []),
        ("repeatable.survive_and_extract_on", ["Woods"]),
        ("repeatable.via_exit", ["Survive on Woods", "Outskirts"]),
        ("repeatable.count_times", ["Survive on Woods", 3]),
        ("repeatable.target_scavs", []),
        ("repeatable.target_pmcs", []),
        ("repeatable.target_usec", []),
        ("repeatable.target_bear", []),
        ("repeatable.target_raiders", []),
        ("repeatable.target_rogues", []),
        ("repeatable.target_bosses", []),
        ("repeatable.target_any", []),

        // TraderStanding comparisons
        ("objective.trader_standing_lt", ["Prapor", "0.20"]),
        ("objective.trader_standing_lte", ["Prapor", "0.20"]),
        ("objective.trader_standing_gt", ["Prapor", "0.20"]),
        ("objective.trader_standing_gte", ["Prapor", "0.20"]),
        ("objective.trader_standing_eq", ["Prapor", "0.20"]),
        ("objective.trader_standing_neq", ["Prapor", "0.20"]),
        ("objective.trader_standing_generic", ["Prapor", "~=", "0.20"]),
        ("objective.trader_standing_compares", []),
        ("objective.unknown_value", []),

        // Achievement counter fallbacks
        ("achievement.eliminateTargets", []),
        ("achievement.eliminateTargetNamed", ["5 Scavs"]),
        ("achievement.whileFlashed", ["Eliminate 5 Scavs"]),
        ("achievement.while_affected_by", ["Eliminate 5 Scavs", "Pain"]),
        ("achievement.on_map", ["Eliminate 5 Scavs", "Factory"]),
        ("achievement.transit", []),
        ("achievement.transit_from", ["Customs"]),
        ("achievement.die_in_raid", []),
        ("achievement.die_in_raid_on", ["Labs"]),
        ("achievement.survive_and_extract", []),
        ("achievement.via_exit", ["Survive and extract", "ZB-1011"]),
        ("achievement.extract_status", ["RunThrough"]),
        ("achievement.extract_via", ["ZB-1011"]),
        ("achievement.extract_via_on", ["ZB-1011", "Customs"]),
        ("achievement.extract_from_raid", []),
        ("achievement.extract_on", ["Customs"]),
        ("achievement.count_times", ["Extract on Customs", "5"]),
        ("achievement.visit_location", []),
        ("achievement.visit_named", ["Dorm Room 314"]),
        ("achievement.target_scavs", []),
        ("achievement.target_pmcs", []),
        ("achievement.target_usec", []),
        ("achievement.target_bear", []),
        ("achievement.target_any", []),
    ];

    [Fact]
    public void ProfileValueReaderFallsThroughNullFirstPropertyAndLevel0GeneratorPausesOrScalesActiveCrafts()
    {
        // F-13 (part 1): ProfileValueReader.GetObject falls through null first property to non-null second property.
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

        // F-13 (part 2): Level-0 unbuilt Generator (Active = true, Level = 0, Slots = []) is treated as unpowered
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

        var snapshot = CreateHideoutProvider(hideout, pmc, ProfileAId, "standard", CreateJsonUtil())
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
        var provider = CreateHideoutProvider(hideout, pmc, ProfileAId, "standard", jsonUtil, templates, snapshotCache);

        // State 1: 1 stripped + 1 complete -> InStashCount == 1
        var snap1 = provider.Build(ProfileAId);
        var v1 = snap1.HideoutVersion;
        var recipe1 = Assert.Single(snap1.CraftRecipes!, static r => r.RecipeId == functionalRecipeId);
        var ingredient1 = Assert.Single(recipe1.Ingredients);
        Assert.Equal(WeaponAk74Tpl, ingredient1.TemplateId);
        Assert.Equal(1, ingredient1.InStashCount);

        // F-49: Completed active craft (alreadyFinished, remainingSeconds == 0) computes CompleteTimeUnix = startTimestampUnix + productionTimeSeconds.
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

    [Fact]
    public void MapExfilCatalogExpandsAlpinistReferenceCollectsNestedRequirementTplsAndSuppressesPaidCarWeaponSlot()
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{ParacordTpl} Name"] = "Paracord",
            [$"{RedRebelTpl} Name"] = "Red Rebel ice pick",
            [$"{RoublesTpl} Name"] = "Roubles",
            ["EXFIL_tip_armor"] = "Remove your body armor",
        });

        var globalTable = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RequirementReferences = new RequirementReferences
                {
                    Alpinists =
                    [
                        new Alpinist
                        {
                            Requirement = "HasItem",
                            Id = ParacordTpl,
                            Count = 1,
                        },
                        new Alpinist
                        {
                            Requirement = "WearsItem",
                            Id = RedRebelTpl,
                            Count = 1,
                            RequiredSlot = "Scabbard",
                        },
                        new Alpinist
                        {
                            Requirement = "Empty",
                            RequiredSlot = "ArmorVest",
                            RequirementTip = "EXFIL_tip_armor",
                        },
                    ],
                },
            },
        };

        var woodsLocation = new Location
        {
            Base = Activator.CreateInstance<LocationBase>() with
            {
                Id = "woods",
                Exits =
                [
                    new Exit
                    {
                        ExfiltrationTime = default!,
                        Name = "Mountain Stash Cliff",
                        PassageRequirement = RequirementState.Reference,
                        Id = "Alpinist",
                        EligibleForPMC = true,
                    },
                    new Exit
                    {
                        ExfiltrationTime = default!,
                        Name = "South V-Ex",
                        PassageRequirement = RequirementState.TransferItem,
                        Id = RoublesTpl,
                        Count = 5000,
                        RequiredSlot = EquipmentSlots.FirstPrimaryWeapon,
                        EligibleForPMC = true,
                    },
                ],
            },
        };

        var locationTable = CreateLocationTable(woods: woodsLocation);
        var exfilCatalog = new SptMapExfilCatalog(locationTable, localeCatalog, displayNames, globalTable);
        var woodsExfils = exfilCatalog.GetExfilsForMap("woods");

        Assert.Equal(2, woodsExfils.Count);

        // F-06: Reference -> Alpinist expands from GlobalTable into Paracord + Red Rebel + Empty ArmorVest.
        var alpinistExfil = Assert.Single(woodsExfils, static e => e.ExitName == "Mountain Stash Cliff");
        Assert.NotNull(alpinistExfil.Requirements);
        Assert.Equal(3, alpinistExfil.Requirements!.Count);
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "HasItem"
                && r.RequiredItemTpl == ParacordTpl
                && r.RequiredItemLabel == "Paracord"
                && r.RequiredItemCount == 1);
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "WearsItem"
                && r.RequiredItemTpl == RedRebelTpl
                && r.RequiredItemLabel == "Red Rebel ice pick"
                && r.RequiredSlot == "Scabbard");
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "Empty"
                && r.RequiredItemTpl is null
                && r.RequiredSlot == "ArmorVest"
                && r.RequirementTip == "Remove your body armor");

        // U-20: TransferItem paid car extract suppresses bogus RequiredSlot = "FirstPrimaryWeapon".
        var carExfil = Assert.Single(woodsExfils, static e => e.ExitName == "South V-Ex");
        Assert.Equal("TransferItem", carExfil.PassageRequirement);
        Assert.Equal(RoublesTpl, carExfil.RequiredItemTpl);
        Assert.Equal(5000, carExfil.RequiredItemCount);
        Assert.Null(carExfil.RequiredSlot);

        // F-06: AddExfilTemplateIds collects nested exfil.Requirements[*].RequiredItemTpl.
        var trackedTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ProfileRequiredItemInventorySnapshotProvider.AddExfilTemplateIds(
            trackedTpls,
            CreateEmptyTree("idx-exfils"),
            exfilCatalog);
        Assert.Contains(ParacordTpl, trackedTpls);
        Assert.Contains(RedRebelTpl, trackedTpls);
        Assert.Contains(RoublesTpl, trackedTpls);
    }

    [Fact]
    public void OwnedKeyStatusExtractorHandlesExhaustedKeysAndInvalidatesItemsVersionWhenPouchKeyDecrementsWithStashSpare()
    {
        const string stashRoot = "660000000000000000000001";
        const string equipmentRoot = "660000000000000000000002";
        const string pouchId = "660000000000000000000003";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(Dorm206KeyTpl)] = new TemplateItem
        {
            Id = new MongoId(Dorm206KeyTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { MaximumNumberOfUsage = 40 },
        };
        var itemCatalog = new SptItemTemplateCatalog(templates);
        var trackedKeys = new HashSet<string>([Dorm206KeyTpl], StringComparer.OrdinalIgnoreCase);

        // 1) 0/40 exhausted key in pouch + 40/40 spare in stash
        var exhaustedPlusSparePmc = CreateKeyPmc(
            stashRoot,
            equipmentRoot,
            pouchId,
            pouchUsedCount: 40,
            stashUsedCount: 0);
        var statusWithSpare = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(exhaustedPlusSparePmc),
            trackedKeys,
            itemCatalog));
        Assert.Equal(0, statusWithSpare.InPouchCount);
        Assert.Equal(1, statusWithSpare.InStashCount);
        Assert.Equal(1, statusWithSpare.ExhaustedCount);
        Assert.Null(statusWithSpare.PouchRemainingUses);
        Assert.Equal(40, statusWithSpare.StashRemainingUses);
        Assert.Equal(40, statusWithSpare.RemainingUses);
        Assert.Equal(40, statusWithSpare.MaxUses);

        // 2) Single 0/40 dead key in pouch
        var singleDeadPmc = CreateKeyPmc(
            stashRoot,
            equipmentRoot,
            pouchId,
            pouchUsedCount: 40,
            stashUsedCount: null);
        var singleDeadStatus = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(singleDeadPmc),
            trackedKeys,
            itemCatalog));
        Assert.Equal(0, singleDeadStatus.InPouchCount);
        Assert.Equal(0, singleDeadStatus.InStashCount);
        Assert.Equal(1, singleDeadStatus.ExhaustedCount);
        Assert.Null(singleDeadStatus.PouchRemainingUses);
        Assert.Equal(0, singleDeadStatus.RemainingUses);

        // 3) ItemsVersion changes when pouch key uses decrement (25/40 -> 24/40) even while a 40/40 stash spare exists.
        var profile = new TaskStatusProfileDto(ProfileAId, "KeyRunner", "Usec", 20);
        var invBefore = PmcProfileReader.ReadInventory(CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 15, stashUsedCount: 0));
        var invAfter = PmcProfileReader.ReadInventory(CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 16, stashUsedCount: 0));

        var keysBefore = OwnedKeyStatusExtractor.Extract(invBefore, trackedKeys, itemCatalog);
        var keysAfter = OwnedKeyStatusExtractor.Extract(invAfter, trackedKeys, itemCatalog);
        Assert.Equal(25, Assert.Single(keysBefore).PouchRemainingUses);
        Assert.Equal(40, Assert.Single(keysBefore).StashRemainingUses);
        Assert.Equal(24, Assert.Single(keysAfter).PouchRemainingUses);
        Assert.Equal(40, Assert.Single(keysAfter).StashRemainingUses);

        var counter = new ProfileInventoryCounter(itemCatalog, templates);
        var versionBefore = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-keys",
            trackedKeys,
            counter.CountRelevantItems(invBefore, trackedKeys, itemCatalog, equippedItemIds: null),
            ownedKeys: keysBefore);
        var versionAfter = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-keys",
            trackedKeys,
            counter.CountRelevantItems(invAfter, trackedKeys, itemCatalog, equippedItemIds: null),
            ownedKeys: keysAfter);

        Assert.NotEqual(versionBefore, versionAfter);
    }

    [Fact]
    public void InventoryCounterCarriedCountArmorInsertFactoryMaxDurabilityCashExclusionsDogtagBarterExpansionAndLoadoutEquippedIds()
    {
        ProfileRequiredItemInventorySnapshotProvider.InvalidateStaticCache();
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-items-");
        try
        {
            const string stashRoot = "660000000000000000000001";
            const string equipmentRoot = "660000000000000000000002";
            const string backpackId = "660000000000000000000003";
            const string pouchShellId = "660000000000000000000004";
            const string pocketsId = "660000000000000000000005";
            const string mannequinRoot = "660000000000000000000006";
            const string carrierId = "660000000000000000000007";
            const string frontPlateId = "660000000000000000000008";
            const string specialDirectId = "660000000000000000000009";
            const string specialPocketId = "66000000000000000000000a";
            const string pouchCargoId = "66000000000000000000000b";
            const string pocketCargoId = "66000000000000000000000c";

            var templates = CreateEmptyTemplateTable();
            templates.Items[new MongoId(PlateCarrierTpl)] = new TemplateItem
            {
                Id = new MongoId(PlateCarrierTpl),
                Type = "Item",
                Properties = new TemplateItemProperties(),
            };
            templates.Items[new MongoId(ArmorPlateTpl)] = new TemplateItem
            {
                Id = new MongoId(ArmorPlateTpl),
                Type = "Item",
                Properties = new TemplateItemProperties
                {
                    MaxDurability = 85d,
                    Durability = 85d,
                },
            };
            templates.Items[new MongoId(DogTagCategoryNodeTpl)] = new TemplateItem
            {
                Properties = default!,
                Id = new MongoId(DogTagCategoryNodeTpl),
                Type = "Node",
            };
            templates.Items[new MongoId(BearDogtagTpl)] = new TemplateItem
            {
                Properties = default!,
                Id = new MongoId(BearDogtagTpl),
                Parent = new MongoId(DogTagCategoryNodeTpl),
                Type = "Item",
            };
            templates.Items[new MongoId(UsecDogtagTpl)] = new TemplateItem
            {
                Properties = default!,
                Id = new MongoId(UsecDogtagTpl),
                Parent = new MongoId(DogTagCategoryNodeTpl),
                Type = "Item",
            };
            var itemCatalog = new SptItemTemplateCatalog(templates);

            var pmc = new PmcData
            {
                Info = new SptInfo
                {
                    Nickname = "Operator",
                    Side = "Usec",
                    Level = 35,
                    GameVersion = "standard",
                },
                Inventory = new BotBaseInventory
                {
                    Stash = new MongoId(stashRoot),
                    Equipment = new MongoId(equipmentRoot),
                    HideoutAreaStashes = new Dictionary<string, MongoId>
                    {
                        ["PlaceOfFame"] = new MongoId(mannequinRoot),
                    },
                    Items =
                    [
                        new SptItem { Id = new MongoId(stashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
                        new SptItem { Id = new MongoId(equipmentRoot), Template = new MongoId("55d7217a4bdc2d86028b456d") },
                        new SptItem { Id = new MongoId(mannequinRoot), Template = new MongoId("64381b582bb1c50236000001") },
                        new SptItem { Id = new MongoId(backpackId), Template = new MongoId("545cdae64bdc2d39198b4568"), ParentId = equipmentRoot, SlotId = "Backpack" },
                        new SptItem { Id = new MongoId(pouchShellId), Template = new MongoId("5857a8bc2459772bad15db29"), ParentId = equipmentRoot, SlotId = "SecuredContainer" },
                        new SptItem { Id = new MongoId(pocketsId), Template = new MongoId("627a4e6b255f7527fb05a0f6"), ParentId = equipmentRoot, SlotId = "Pockets" },
                        new SptItem { Id = new MongoId(specialDirectId), Template = new MongoId(ParacordTpl), ParentId = equipmentRoot, SlotId = "SpecialSlot1" },
                        new SptItem { Id = new MongoId(specialPocketId), Template = new MongoId(RedRebelTpl), ParentId = pocketsId, SlotId = "SpecialSlot2" },

                        // FIR Salewas: 2 in Backpack (Carried) + 1 in SecuredContainer (pouch cargo) + 4 in Stash -> Count = 7, CarriedCount = 3
                        new SptItem { Id = new MongoId("660000000000000000000011"), Template = new MongoId(SalewaTpl), ParentId = backpackId, SlotId = "main", Upd = new Upd { StackObjectsCount = 2, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId(pouchCargoId), Template = new MongoId(SalewaTpl), ParentId = pouchShellId, SlotId = "main", Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId("660000000000000000000012"), Template = new MongoId(SalewaTpl), ParentId = stashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 4, SpawnedInSession = true } },

                        // Non-FIR Salewas solely in Stash -> Count = 5, CarriedCount = 0
                        new SptItem { Id = new MongoId("660000000000000000000013"), Template = new MongoId(SalewaTpl), ParentId = stashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 5, SpawnedInSession = false } },

                        // Regular pocket cargo (NOT equipped)
                        new SptItem { Id = new MongoId(pocketCargoId), Template = new MongoId(AmmoTpl), ParentId = pocketsId, SlotId = "pocket1", Upd = new Upd { StackObjectsCount = 30 } },

                        // Plate carrier in stash with degraded plate (35/35 repairable vs 85 factory template MaxDurability)
                        new SptItem { Id = new MongoId(carrierId), Template = new MongoId(PlateCarrierTpl), ParentId = stashRoot, SlotId = "hideout", Upd = new Upd { SpawnedInSession = true } },
                        new SptItem
                        {
                            Id = new MongoId(frontPlateId),
                            Template = new MongoId(ArmorPlateTpl),
                            ParentId = carrierId,
                            SlotId = "Front_plate",
                            Upd = new Upd
                            {
                                Repairable = new UpdRepairable { Durability = 35d, MaxDurability = 35d },
                            },
                        },

                        // Spendable cash: 100k RUB in Stash + 50k RUB in SecuredContainer = 150k RUB
                        new SptItem { Id = new MongoId("660000000000000000000021"), Template = new MongoId(RoublesTpl), ParentId = stashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 100_000 } },
                        new SptItem { Id = new MongoId("660000000000000000000022"), Template = new MongoId(RoublesTpl), ParentId = pouchShellId, SlotId = "main", Upd = new Upd { StackObjectsCount = 50_000 } },

                        // Cash inside HideoutAreaStashes (InventoryLocation.Excluded) -> MUST be excluded!
                        new SptItem { Id = new MongoId("660000000000000000000023"), Template = new MongoId(RoublesTpl), ParentId = mannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 500_000 } },
                        new SptItem { Id = new MongoId("660000000000000000000024"), Template = new MongoId(DollarsTpl), ParentId = mannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 2_500 } },
                        new SptItem { Id = new MongoId("660000000000000000000025"), Template = new MongoId(EurosTpl), ParentId = mannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 1_800 } },
                    ],
                },
            };

            var parsedInventory = PmcProfileReader.ReadInventory(pmc);

            // F-32 / Loadout equippedItemIds: marks SecuredContainer shell and SpecialSlot items without marking pouch or pocket cargo.
            var loadoutExtractor = new PmcLoadoutSnapshotExtractor();
            var (_, equippedItemIds) = loadoutExtractor.ExtractWithEquippedIds(parsedInventory, displayNameResolver: null);
            Assert.Contains(pouchShellId, equippedItemIds);
            Assert.Contains(specialDirectId, equippedItemIds);
            Assert.Contains(specialPocketId, equippedItemIds);
            Assert.DoesNotContain(pouchCargoId, equippedItemIds);
            Assert.DoesNotContain(pocketCargoId, equippedItemIds);

            // F-25 & F-29: CarriedCount on carried/pouch vs stash stacks + GetArmorInsertPercentage factory template MaxDurability (85 vs 35).
            var counter = new ProfileInventoryCounter(itemCatalog, templates);
            var relevant = new HashSet<string>([SalewaTpl, PlateCarrierTpl], StringComparer.OrdinalIgnoreCase);
            var stacks = counter.CountRelevantItems(parsedInventory, relevant, itemCatalog, equippedItemIds);

            var firSalewaStack = Assert.Single(stacks, static s => s.TemplateId == SalewaTpl && s.FoundInRaid);
            Assert.Equal(7L, firSalewaStack.Count);
            Assert.Equal(3L, firSalewaStack.CarriedCount);

            var stashSalewaStack = Assert.Single(stacks, static s => s.TemplateId == SalewaTpl && !s.FoundInRaid);
            Assert.Equal(5L, stashSalewaStack.Count);
            Assert.Equal(0L, stashSalewaStack.CarriedCount);

            var carrierStack = Assert.Single(stacks, static s => s.TemplateId == PlateCarrierTpl);
            Assert.NotNull(carrierStack.DurabilityPercent);
            Assert.Equal(35d / 85d * 100d, carrierStack.DurabilityPercent!.Value, precision: 6);

            // F-30: AddBarterCostTemplateIds expands parent DogTag category node into concrete child dogtag TPLs.
            var barterExpanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var barterOffers = new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase)
            {
                [LedxTpl] =
                [
                    new TraderItemOfferDto(
                        AssortId: "assort-dogtag-barter",
                        ItemTpl: LedxTpl,
                        TraderId: PraporId,
                        TraderName: "Prapor",
                        LoyaltyLevel: 3,
                        IsBarter: true,
                        Costs:
                        [
                            new TraderOfferCostItemDto(DogTagCategoryNodeTpl, "Dogtag", 10, IsCurrency: false, DogtagMinLevel: 15),
                        ]),
                ],
            };
            ProfileRequiredItemInventorySnapshotProvider.AddBarterCostTemplateIds(barterExpanded, barterOffers, itemCatalog);
            Assert.Contains(BearDogtagTpl, barterExpanded);
            Assert.Contains(UsecDogtagTpl, barterExpanded);
            Assert.DoesNotContain(DogTagCategoryNodeTpl, barterExpanded);

            // F-07: ExtractCashBalances excludes cash inside HideoutAreaStashes (InventoryLocation.Excluded).
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "profile-sel.json"),
                new SptProfile
                {
                    ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                    CharacterData = new Characters { PmcData = pmc },
                });
            var indexProvider = CreatePreloadedTaskIndexProvider(
                CreateEmptyTree("idx-cash-check"),
                tempDir.FullName,
                jsonUtil,
                logger);
            var itemsProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                indexProvider,
                counter,
                new HideoutCatalogFileService(CreateHideoutTable(), jsonUtil),
                new RaidBoardSnapshotCache(),
                itemCatalog,
                jsonUtil);

            var itemsSnapshot = itemsProvider.Build(ProfileAId);
            Assert.NotNull(itemsSnapshot.CashBalances);
            Assert.Equal(150_000L, itemsSnapshot.CashBalances!.Rub);
            Assert.Equal(0L, itemsSnapshot.CashBalances.Usd);
            Assert.Equal(0L, itemsSnapshot.CashBalances.Eur);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void EditionTokenNormalizerCanonicalizesUnheardAndTaskIndexBuilderSuppressesEditionRejectedProductionSchemeReinjection()
    {
        // F-21 (part 1): EditionTokenNormalizer canonicalizes "Unheard", "The Unheard Edition", hyphens, and spaces consistently.
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("Unheard"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("The Unheard Edition"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("unheard-edition"));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("  THE   UNHEARD-EDITION  "));
        Assert.Equal("unheard_edition", EditionTokenNormalizer.Normalize("unheard_edition"));
        Assert.Equal("edge_of_darkness", EditionTokenNormalizer.Normalize("Edge of Darkness"));
        Assert.Equal("edge_of_darkness", EditionTokenNormalizer.Normalize("edge-of-darkness"));
        Assert.Equal("prepare_for_escape", EditionTokenNormalizer.Normalize("Prepare for Escape"));
        Assert.Equal(string.Empty, EditionTokenNormalizer.Normalize("   "));

        // F-21 (part 2): Thirsty - Secrets: TaskIndexBuilder & TaskIndexTreeBuilder suppress HideoutTaskProductionUnlockIndex
        // re-injection when the task's own ProductionScheme reward for that product TPL was rejected by edition filtering.
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-thirsty-");
        try
        {
            const string thirstySecretsId = "67449e4d37857f429c080a4b";
            const string secretCraftProductTpl = "67449b6c89d5e126030331b5";

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [$"{thirstySecretsId} name"] = "Thirsty - Secrets",
                [$"{secretCraftProductTpl} Name"] = "Secret Hydration Pack",
                ["hideout_area_10_name"] = "Workbench",
                [$"{PraporId} Nickname"] = "Prapor",
            });

            var templates = CreateEmptyTemplateTable();
            var questJson = $$"""
                {
                  "_id": "{{thirstySecretsId}}",
                  "QuestName": "Thirsty - Secrets",
                  "name": "{{thirstySecretsId}} name",
                  "traderId": "{{PraporId}}",
                  "location": "any",
                  "type": "Completion",
                  "restartable": false,
                  "note": "",
                  "isKey": false,
                  "status": 0,
                  "changeQuestMessageText": "",
                  "progressSource": "",
                  "rankingModes": [],
                  "gameModes": [],
                  "arenaLocations": [],
                  "instantComplete": false,
                  "secretQuest": false,
                  "canShowNotificationsInGame": true,
                  "description": "",
                  "failMessageText": "",
                  "startedMessageText": "",
                  "successMessageText": "",
                  "acceptPlayerMessage": "",
                  "declinePlayerMessage": "",
                  "completePlayerMessage": "",
                  "image": "",
                  "side": "Pmc",
                  "conditions": {
                    "AvailableForStart": [],
                    "AvailableForFinish": [
                      {
                        "id": "67449e4d37857f429c080a4c",
                        "index": 0,
                        "dynamicLocale": false,
                        "conditionType": "HandoverItem",
                        "target": ["{{SalewaTpl}}"],
                        "value": 1
                      }
                    ],
                    "Fail": []
                  },
                  "rewards": {
                    "Started": [],
                    "Success": [
                      {
                        "id": "67449e4d37857f429c080a4d",
                        "type": "ProductionScheme",
                        "traderId": 10,
                        "loyaltyLevel": 2,
                        "unavailableInGameEditions": ["The Unheard Edition"],
                        "items": [
                          {
                            "_id": "67449e4d37857f429c080a4e",
                            "_tpl": "{{secretCraftProductTpl}}"
                          }
                        ]
                      }
                    ],
                    "Fail": []
                  }
                }
                """;
            templates.Quests[new MongoId(thirstySecretsId)] = jsonUtil.Deserialize<SptQuest>(questJson)!;

            // Hideout recipe references QuestComplete on thirstySecretsId WITHOUT a recipe-level GameVersion gate.
            var hideout = CreateHideoutTable();
            hideout.Production!.Recipes!.Add(CreateRecipe(
                id: "770000000000000000000901",
                areaType: HideoutAreas.Workbench,
                endProductTpl: secretCraftProductTpl,
                locked: true,
                requirements:
                [
                    new Requirement { Type = "Area", AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2 },
                    new Requirement { Type = "QuestComplete", QuestId = new MongoId(thirstySecretsId) },
                ]));

            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var skillNames = new SkillDisplayNameResolver(displayNames);
            var phraseCatalog = new ServerPhraseCatalog(localeCatalog);
            var rewardExtractor = new TaskIndexRewardExtractor(displayNames, traderLocale, hideoutLocale, skillNames, phraseCatalog);
            var traders = new TradersTable();
            var assortUnlocks = new TraderTaskAssortUnlockIndex(traders, templates, static _ => "Prapor", static id => id, static id => id);
            var serviceUnlocks = new TraderTaskServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Prapor", static (s, _) => s);
            var productionUnlocks = new HideoutTaskProductionUnlockIndex(
                logger,
                new HideoutProductionCatalogFileService(hideout, jsonUtil),
                hideoutLocale,
                displayNames);

            // Confirm HideoutTaskProductionUnlockIndex on its own returns the un-gated recipe reward.
            Assert.Single(productionUnlocks.GetRewardsForTask(thirstySecretsId, "Unheard"));

            var questConfig = CreateEmptyQuestConfig();
            var runtimeState = new TaskIndexRuntimeState();
            var questHelper = CreateQuestHelperWithTemplates(templates, questConfig);
            var sourceReader = new SptQuestSourceReader(questHelper, runtimeState, logger);
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);

            var builder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir.FullName, "vis.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: new SptTaskConfigProvider(questConfig),
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(questConfig)),
                mapLocale: mapLocale,
                traderLocale: traderLocale,
                taskAssortUnlockIndex: assortUnlocks,
                taskServiceUnlockIndex: serviceUnlocks,
                hideoutLocale: hideoutLocale,
                taskProductionUnlockIndex: productionUnlocks,
                taskSourceReader: sourceReader,
                rewardExtractor: rewardExtractor,
                logger: logger,
                displayNameResolver: displayNames);
            var treeBuilder = new TaskIndexTreeBuilder(rewardExtractor, assortUnlocks, serviceUnlocks, productionUnlocks);

            // Unheard profile ("Unheard" token vs "The Unheard Edition" reward exclusion) -> 0 ProductionScheme rewards in both index & tree!
            var unheardBuild = builder.Build(new TaskIndexBuildContext(RaidBoardVersions.ApiVersion, 79), "usec|Unheard");
            Assert.True(unheardBuild.Success);
            var unheardIndexTask = Assert.Single(unheardBuild.Dto.Tasks);
            Assert.Empty(unheardIndexTask.Rewards);

            var unheardTree = treeBuilder.BuildTreeFromIndex(unheardBuild.Dto, 1);
            var unheardTreeTask = Assert.Single(Assert.Single(unheardTree.Traders).Tasks);
            Assert.Empty(unheardTreeTask.Rewards);

            // Standard profile -> single deduplicated ProductionScheme reward present in both index & tree!
            var standardBuild = builder.Build(new TaskIndexBuildContext(RaidBoardVersions.ApiVersion, 79), "usec|standard");
            Assert.True(standardBuild.Success);
            var standardReward = Assert.Single(Assert.Single(standardBuild.Dto.Tasks).Rewards);
            Assert.Equal("ProductionScheme", standardReward.Type);
            Assert.Equal(secretCraftProductTpl, standardReward.SourceItemTpl);

            var standardTree = treeBuilder.BuildTreeFromIndex(standardBuild.Dto, 1);
            var standardTreeReward = Assert.Single(Assert.Single(Assert.Single(standardTree.Traders).Tasks).Rewards);
            Assert.Equal("ProductionScheme", standardTreeReward.Type);
            Assert.Equal(secretCraftProductTpl, standardTreeReward.SourceItemTpl);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void IntoTheInfernoOverrideTargetsCustomsInferredMinLevelsHonorsOrAndGroupsAndStatusProviderAvoidsDispersedUnlockFabrication()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

        // 1) F-48: Shipped TaskMapOverrideCatalog resolves Into the Inferno (66e01aca214f88109006a4b5:66e19b019f1774a3038c0c67)
        // to include "bigmap" (Customs) and NOT "lighthouse".
        var overrideCatalog = new TaskMapOverrideCatalog(logger);
        Assert.True(overrideCatalog.TryResolveScoped(
            "66e01aca214f88109006a4b5",
            "66e19b019f1774a3038c0c67",
            out var infernoMaps));
        Assert.Contains("bigmap", infernoMaps, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("lighthouse", infernoMaps, StringComparer.OrdinalIgnoreCase);

        // 2) F-51: ApplyInferredMinLevels uses Math.Min within disjunctive OR multi-target Quest conditions
        // and Math.Max across conjunctive AND conditions.
        using var orOnlyDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-or-multi",
                "conditionType": "Quest",
                "target": ["q-lvl-12", "q-lvl-30"],
                "status": [4]
              }
            ]
            """);
        using var orAndDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-or-shared",
                "conditionType": "Quest",
                "target": "q-lvl-12",
                "status": [4]
              },
              {
                "id": "cond-or-shared",
                "conditionType": "Quest",
                "target": "q-lvl-30",
                "status": [4]
              },
              {
                "id": "cond-and-gate",
                "conditionType": "Quest",
                "target": "q-lvl-20",
                "status": [4]
              }
            ]
            """);
        using var pureAndDoc = JsonDocument.Parse("""
            [
              {
                "id": "cond-and-1",
                "conditionType": "Quest",
                "target": "q-lvl-12",
                "status": [4]
              },
              {
                "id": "cond-and-2",
                "conditionType": "Quest",
                "target": "q-lvl-30",
                "status": [4]
              }
            ]
            """);

        var prereqGroupsByTaskId = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["q-or-only"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(orOnlyDoc.RootElement.EnumerateArray()),
            ["q-or-and"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(orAndDoc.RootElement.EnumerateArray()),
            ["q-pure-and"] = TaskConditionTreeScanner.ExtractPrerequisiteGroups(pureAndDoc.RootElement.EnumerateArray()),
        };

        var rawTasks = new List<TaskIndexTaskDto>
        {
            CreateSimpleIndexTask("q-lvl-12", minLevel: 12),
            CreateSimpleIndexTask("q-lvl-20", minLevel: 20),
            CreateSimpleIndexTask("q-lvl-30", minLevel: 30),
            CreateSimpleIndexTask("q-or-only", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30"]),
            CreateSimpleIndexTask("q-or-and", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30", "q-lvl-20"]),
            CreateSimpleIndexTask("q-pure-and", minLevel: 1, prereqIds: ["q-lvl-12", "q-lvl-30"]),
        };

        var inferred = TaskIndexBuilder.ApplyInferredMinLevels(rawTasks, prereqGroupsByTaskId)
            .ToDictionary(static t => t.TaskId, static t => t.MinLevel);
        Assert.Equal(12, inferred["q-or-only"]);
        Assert.Equal(20, inferred["q-or-and"]);
        Assert.Equal(30, inferred["q-pure-and"]);

        // 3) U-22: ProfileTaskStatusSnapshotProvider does not synthesize exact fallback AvailableAfterUnlockUnix
        // when AvailableAfterSecondsMax > AvailableAfterSeconds, while preserving direct profile AvailableAfter timestamps.
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-availafter-");
        try
        {
            const string prereqId = "660000000000000000000a01";
            const string dispersedNoDirectId = "660000000000000000000a02";
            const string dispersedWithDirectId = "660000000000000000000a03";
            const string fixedDelayNoDirectId = "660000000000000000000a04";
            const long prereqCompletedUnix = 1_700_000_000L;
            const long authoritativeDirectUnix = 1_700_005_432L;

            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: RaidBoardVersions.ApiVersion,
                IndexVersion: "idx-avail-after",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new TaskTreeIndexStatsDto(1, 4, 0, 0),
                Traders:
                [
                    new TaskTreeTraderDto(
                        TraderId: PraporId,
                        Name: "Prapor",
                        Tasks:
                        [
                            CreateSimpleTreeTask(prereqId, unlockedBy: []),
                            CreateSimpleTreeTask(
                                dispersedNoDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, dispersedNoDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: 7200),
                                ]),
                            CreateSimpleTreeTask(
                                dispersedWithDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, dispersedWithDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: 7200),
                                ]),
                            CreateSimpleTreeTask(
                                fixedDelayNoDirectId,
                                unlockedBy:
                                [
                                    new TaskLinkDtoV2("OnComplete", prereqId, fixedDelayNoDirectId, PraporId, [4], availableAfterSeconds: 3600, availableAfterSecondsMax: null),
                                ]),
                        ]),
                ]);

            var pmc = new PmcData
            {
                Info = new SptInfo
                {
                    Nickname = "TimerTester",
                    Side = "Usec",
                    Level = 30,
                    GameVersion = "standard",
                },
                Quests =
                [
                    new SptQuestStatus
                    {
                        QId = new MongoId(prereqId),
                        StartTime = 0,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new Dictionary<QuestStatusEnum, double>
                        {
                            [QuestStatusEnum.Success] = prereqCompletedUnix,
                        },
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(dispersedNoDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(dispersedWithDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                        AvailableAfter = authoritativeDirectUnix,
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(fixedDelayNoDirectId),
                        StartTime = 0,
                        Status = QuestStatusEnum.AvailableAfter,
                        StatusTimers = [],
                    },
                ],
            };

            var jsonUtil = CreateJsonUtil();
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "sel.json"),
                new SptProfile
                {
                    ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                    CharacterData = new Characters { PmcData = pmc },
                });
            var indexProvider = CreatePreloadedTaskIndexProvider(tree, tempDir.FullName, jsonUtil, logger);
            var statusProvider = new ProfileTaskStatusSnapshotProvider(
                profileResolver,
                indexProvider,
                new TaskStatusVersionCache(),
                new RaidBoardSnapshotCache());

            var status = statusProvider.BuildStatusSnapshot(ProfileAId);
            var statusById = status.Tasks.ToDictionary(static t => t.TaskId, StringComparer.OrdinalIgnoreCase);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[dispersedNoDirectId].Status);
            Assert.Null(statusById[dispersedNoDirectId].AvailableAfterUnlockUnix);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[dispersedWithDirectId].Status);
            Assert.Equal(authoritativeDirectUnix, statusById[dispersedWithDirectId].AvailableAfterUnlockUnix);

            Assert.Equal(TaskStatus.AvailableAfter, statusById[fixedDelayNoDirectId].Status);
            Assert.Equal(prereqCompletedUnix + 3600L, statusById[fixedDelayNoDirectId].AvailableAfterUnlockUnix);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ServerPhraseCatalogResolvesAll17LocalesForSyntheticRepeatablesTraderStandingNicknamesAndAchievementFallbacks()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-phrases-");
        try
        {
            var supportedLocales = ServerPhraseCatalog.SupportedLocaleCodes
                .OrderBy(static code => code, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Equal(17, supportedLocales.Length);
            Assert.Equal(
                ["ch", "cz", "en", "es", "es-mx", "fr", "ge", "hu", "it", "jp", "kr", "pl", "po", "ro", "ru", "sk", "tu"],
                supportedLocales);

            // 1) Validate every supplemental phrase template & format placeholder across all 17 locales.
            foreach (var localeCode in supportedLocales)
            {
                foreach (var (key, args) in s_supplementalPhraseChecks)
                {
                    var template = ServerPhraseCatalog.Get(localeCode, key);
                    Assert.False(string.IsNullOrWhiteSpace(template), $"Empty template for locale '{localeCode}', key '{key}'");
                    Assert.NotEqual(key, template);

                    var formatted = ServerPhraseCatalog.Format(localeCode, key, args);
                    Assert.False(string.IsNullOrWhiteSpace(formatted), $"Empty formatted string for locale '{localeCode}', key '{key}'");
                    Assert.DoesNotContain("{0}", formatted, StringComparison.Ordinal);
                    Assert.DoesNotContain("{1}", formatted, StringComparison.Ordinal);
                    Assert.DoesNotContain("{2}", formatted, StringComparison.Ordinal);
                }
            }

            // 2) End-to-end verification across all 17 locales for:
            //    - Synthetic repeatable objectives (Kills, FindItem FIR, ExitStatus via exit)
            //    - TraderStanding comparisons resolving localized trader nickname instead of raw 24-hex trader ID
            //    - Achievement counter fallbacks (Kills while flashed on map, Survived via exit, VisitPlace)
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
            var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
            var displayNames = new SptDisplayNameResolver(
                localeCatalog,
                new TaskLocaleTextResolver(localeCatalog),
                new ItemDisplayNameResolver(localeCatalog, itemCatalog),
                new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
                new CustomizationDisplayNameResolver(localeCatalog, fallback),
                new AchievementDisplayNameResolver(localeCatalog, fallback));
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

                var expectedNick = string.Equals(code, "ru", StringComparison.OrdinalIgnoreCase)
                    ? "Прапор"
                    : $"Prapor_{code}";

                // TraderStanding comparisons resolve trader nickname instead of raw 24-hex trader ID.
                foreach (var op in new[] { "<", "<=", ">", ">=", "==", "!=" })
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

                // Synthetic repeatable objectives format cleanly in the active locale.
                var statusSnapshot = statusProvider.BuildStatusSnapshot(ProfileAId);
                var repeatable = Assert.Single(statusSnapshot.RepeatableTasks!);
                Assert.Equal(ServerPhraseCatalog.Get(code, "repeatable.title_elimination"), repeatable.Title);
                Assert.Equal(2, repeatable.Objectives.Count);
                Assert.Contains("5", repeatable.Objectives[0].Text, StringComparison.Ordinal);
                Assert.Contains($"Salewa_{code}", repeatable.Objectives[1].Text, StringComparison.Ordinal);
                Assert.DoesNotContain("{0}", repeatable.Objectives[0].Text, StringComparison.Ordinal);
                Assert.DoesNotContain("{0}", repeatable.Objectives[1].Text, StringComparison.Ordinal);

                // Achievement counter fallbacks resolve localized strings without raw phrase keys.
                var ach = Assert.Single(achievementCatalog.LoadAll());
                Assert.Equal(3, ach.Conditions.Count);
                foreach (var cond in ach.Conditions)
                {
                    Assert.False(string.IsNullOrWhiteSpace(cond.Text));
                    Assert.DoesNotContain("achievement.", cond.Text, StringComparison.Ordinal);
                    Assert.DoesNotContain("{0}", cond.Text, StringComparison.Ordinal);
                    Assert.Contains($"Customs_{code}", cond.Text, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void BuildMetaPayloadIncludesActiveRepeatableTaskRequiredRewardAndBarterCostTplsInOffersAndHandbook()
    {
        RaidBoardUiMetadataHelper.InvalidateCache();
        const string repeatableReqTpl = "660000000000000000000c01";
        const string repeatableRewardTpl = "660000000000000000000c02";
        const string repeatableBarterCostTpl = "660000000000000000000c03";
        const string handbookCategoryId = "5b5f757486f774093e6cb507";
        const string reqAssortId = "660000000000000000000c11";
        const string rewardAssortId = "660000000000000000000c12";

        var jsonUtil = CreateJsonUtil();
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{PraporId} Nickname"] = "Prapor",
            [$"{repeatableReqTpl} Name"] = "Daily Required Item",
            [$"{repeatableRewardTpl} Name"] = "Daily Reward Item",
            [$"{repeatableBarterCostTpl} Name"] = "Daily Barter Cost Item",
        });

        var templates = CreateEmptyTemplateTable(
            handbook: new HandbookBase
            {
                Categories =
                [
                    new HandbookCategory
                    {
                        Id = new MongoId(handbookCategoryId),
                        Icon = "/files/handbook/icon_gear_components.png",
                    },
                ],
                Items =
                [
                    new HandbookItem { Id = new MongoId(repeatableReqTpl), ParentId = new MongoId(handbookCategoryId), Price = 18_500 },
                    new HandbookItem { Id = new MongoId(repeatableRewardTpl), ParentId = new MongoId(handbookCategoryId), Price = 64_000 },
                    new HandbookItem { Id = new MongoId(repeatableBarterCostTpl), ParentId = new MongoId(handbookCategoryId), Price = 11_200 },
                ],
            });

        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new SptItem { Id = new MongoId(reqAssortId), Template = new MongoId(repeatableReqTpl), ParentId = "hideout" },
                        new SptItem { Id = new MongoId(rewardAssortId), Template = new MongoId(repeatableRewardTpl), ParentId = "hideout" },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(reqAssortId)] =
                        [
                            [new BarterScheme { Template = new MongoId(repeatableBarterCostTpl), Count = 2 }],
                        ],
                        [new MongoId(rewardAssortId)] =
                        [
                            [new BarterScheme { Template = new MongoId(RoublesTpl), Count = 70_000 }],
                        ],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int>
                    {
                        [new MongoId(reqAssortId)] = 2,
                        [new MongoId(rewardAssortId)] = 3,
                    },
                },
            },
        };

        var rewardJson = $$"""
            {
              "id": "660000000000000000000c21",
              "type": "Item",
              "value": 1,
              "items": [
                {
                  "_id": "660000000000000000000c22",
                  "_tpl": "{{repeatableRewardTpl}}",
                  "upd": { "StackObjectsCount": 1 }
                }
              ]
            }
            """;

        var selectedPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "MetaDaily", Side = "Usec", Level = 28, GameVersion = "standard" },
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
                            Id = new MongoId("710000000000000000000201"),
                            CanShowNotificationsInGame = false,
                            TraderId = new MongoId(PraporId),
                            Location = "any",
                            Name = "Daily",
                            Description = string.Empty,
                            Image = string.Empty,
                            Side = "Pmc",
                            Restartable = true,
                            Type = QuestTypeEnum.Completion,
                            ChangeCost = [],
                            Rewards = new Dictionary<string, List<Reward>>
                            {
                                ["Success"] = [jsonUtil.Deserialize<Reward>(rewardJson)!],
                            },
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
                                        Id = new MongoId("720000000000000000000201"),
                                        DynamicLocale = false,
                                        ConditionType = "HandoverItem",
                                        Target = new ListOrT<string>([repeatableReqTpl], null!),
                                        Value = 1d,
                                    },
                                ],
                            },
                        },
                    ],
                },
            ],
        };

        var traderOffersCatalog = new SptTraderAssortOfferCatalog(
            traders,
            static _ => "Prapor",
            displayNames.ItemNameOrTpl,
            templates: templates);
        var handbookCatalog = new HandbookAssetAndPriceCatalog(templates, new ImageRouterService(), new FileUtil());
        var itemTemplateCatalog = new SptItemTemplateCatalog(templates);

        var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
            modVersion: "1.0.0-bc.1",
            tree: CreateEmptyTree("idx-meta-repeatable"),
            indexState: new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, null, null),
            mapLocale: new MapLocaleResolver(localeCatalog),
            traderLocale: new TraderLocaleResolver(localeCatalog),
            traderAvatars: new TraderAvatarResolver(traders, new ImageRouterService(), new FileUtil()),
            displayNameResolver: displayNames,
            traderAssortOffers: traderOffersCatalog,
            handbookCatalog: handbookCatalog,
            selectedPmc: selectedPmc,
            itemTemplateCatalog: itemTemplateCatalog,
            jsonUtil: jsonUtil);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload, RaidBoardEndpointUtilities.JsonOptions));
        var traderOffers = doc.RootElement.GetProperty("traderOffers");
        Assert.True(traderOffers.TryGetProperty(repeatableReqTpl, out var reqOffers));
        Assert.Equal(reqAssortId, Assert.Single(reqOffers.EnumerateArray()).GetProperty("assortId").GetString());
        Assert.True(traderOffers.TryGetProperty(repeatableRewardTpl, out var rewOffers));
        Assert.Equal(rewardAssortId, Assert.Single(rewOffers.EnumerateArray()).GetProperty("assortId").GetString());

        var itemHandbook = doc.RootElement.GetProperty("itemHandbook");
        Assert.True(itemHandbook.TryGetProperty(repeatableReqTpl, out var reqHandbook));
        Assert.Equal(18_500d, reqHandbook.GetProperty("priceRub").GetDouble());
        Assert.True(itemHandbook.TryGetProperty(repeatableRewardTpl, out var rewHandbook));
        Assert.Equal(64_000d, rewHandbook.GetProperty("priceRub").GetDouble());
        Assert.True(itemHandbook.TryGetProperty(repeatableBarterCostTpl, out var costHandbook));
        Assert.Equal(11_200d, costHandbook.GetProperty("priceRub").GetDouble());
    }

    [Fact]
    public void AssortServiceLocationSignalAndHandbookCatalogsRebuildCleanlyAfterInvalidateAndLocaleSwitch()
    {
        const string taskId = "660000000000000000000d01";
        const string assortId1 = "660000000000000000000d11";
        const string assortId2 = "660000000000000000000d12";
        const string handbookCategoryId = "5b5f757486f774093e6cb507";
        const string lateHandbookItemTpl = "660000000000000000000d21";
        const string lateTaskItemTpl = "660000000000000000000d22";

        var jsonUtil = CreateJsonUtil();
        var activeLocale = "en";

        // 1) F-50: TraderTaskAssortUnlockIndex rebuilds on locale switch AND after .Invalidate() when TradersTable mutates.
        var handbookItems = new List<HandbookItem>();
        var templates = CreateEmptyTemplateTable(
            handbook: new HandbookBase
            {
                Categories =
                [
                    new HandbookCategory
                    {
                        Id = new MongoId(handbookCategoryId),
                        Icon = "/files/handbook/icon_barter_valuables.png",
                    },
                ],
                Items = handbookItems,
            });
        templates.Items[new MongoId(lateTaskItemTpl)] = new TemplateItem
        {
            Id = new MongoId(lateTaskItemTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { QuestItem = true },
        };

        var assortItems = new List<SptItem>
        {
            new() { Id = new MongoId(assortId1), Template = new MongoId(SalewaTpl), ParentId = "hideout" },
        };
        var successQuestAssort = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(assortId1)] = new MongoId(taskId),
        };
        var loyalLevels = new Dictionary<MongoId, int>
        {
            [new MongoId(assortId1)] = 2,
        };
        var servicesList = new List<TraderServiceModel>
        {
            jsonUtil.Deserialize<TraderServiceModel>($$"""
                {
                  "serviceType": "ExUsecLoyalty",
                  "itemsToReceive": [],
                  "requirements": {
                    "completedQuests": ["{{taskId}}"]
                  }
                }
                """)!,
        };

        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                Assort = new TraderAssort
                {
                    Items = assortItems,
                    LoyalLevelItems = loyalLevels,
                },
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
                {
                    ["success"] = successQuestAssort,
                },
                Services = servicesList,
            },
        };

        var assortIndex = new TraderTaskAssortUnlockIndex(
            traders,
            templates,
            traderNameResolver: _ => activeLocale == "ru" ? "Прапор" : "Prapor",
            itemNameResolver: tpl => tpl == SalewaTpl ? "Salewa" : "LEDX",
            customizationNameResolver: static id => id,
            localeCodeProvider: () => activeLocale);

        var enAssortReward = Assert.Single(assortIndex.GetRewardsForTask(taskId));
        Assert.Equal(ServerPhraseCatalog.Format("en", "reward.assortment_unlock_full", "Salewa", "Prapor", 2), enAssortReward.Label);

        // Locale switch rebuilds automatically without stale English cache.
        activeLocale = "ru";
        var ruAssortReward = Assert.Single(assortIndex.GetRewardsForTask(taskId));
        Assert.Equal(ServerPhraseCatalog.Format("ru", "reward.assortment_unlock_full", "Salewa", "Прапор", 2), ruAssortReward.Label);
        Assert.NotEqual(enAssortReward.Label, ruAssortReward.Label);

        // Mutating TradersTable within the same locale stays cached until .Invalidate() is called.
        assortItems.Add(new SptItem { Id = new MongoId(assortId2), Template = new MongoId(LedxTpl), ParentId = "hideout" });
        successQuestAssort[new MongoId(assortId2)] = new MongoId(taskId);
        loyalLevels[new MongoId(assortId2)] = 4;
        Assert.Single(assortIndex.GetRewardsForTask(taskId));

        assortIndex.Invalidate();
        Assert.Equal(2, assortIndex.GetRewardsForTask(taskId).Count);

        // 2) F-50: TraderTaskServiceUnlockIndex rebuilds on locale switch AND after .Invalidate() when services mutate.
        activeLocale = "en";
        var serviceLabelResolver = new TraderServiceRewardLabelResolver();
        var serviceIndex = new TraderTaskServiceUnlockIndex(
            new TraderServiceCatalog(traders),
            traderNameResolver: _ => activeLocale == "fr" ? "Prapor_FR" : "Prapor",
            serviceLabelResolver: (svcType, items) => serviceLabelResolver.ResolveServiceLabel(svcType, items, static id => id, activeLocale),
            localeCodeProvider: () => activeLocale);

        var enServiceReward = Assert.Single(serviceIndex.GetRewardsForTask(taskId));
        Assert.Contains("Rogue support", enServiceReward.Label, StringComparison.Ordinal);

        activeLocale = "fr";
        var frServiceReward = Assert.Single(serviceIndex.GetRewardsForTask(taskId));
        Assert.NotEqual(enServiceReward.Label, frServiceReward.Label);
        Assert.Contains("Prapor_FR", frServiceReward.Label, StringComparison.Ordinal);

        servicesList.Add(jsonUtil.Deserialize<TraderServiceModel>($$"""
            {
              "serviceType": "CultistsAid",
              "itemsToReceive": [],
              "requirements": {
                "completedQuests": ["{{taskId}}"]
              }
            }
            """)!);
        Assert.Single(serviceIndex.GetRewardsForTask(taskId));

        serviceIndex.Invalidate();
        Assert.Equal(2, serviceIndex.GetRewardsForTask(taskId).Count);

        // 3) F-50: SptLocationMapSignalCatalog rebuilds cleanly after .Invalidate().
        var (_, displayNames) = CreateLocalizationStack(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            templates);
        var exits = new List<Exit> { new() { ExfiltrationTime = default!, Id = default!, Name = "ZB-1011" } };
        var bosses = new List<BossLocationSpawn>();
        var forcedSpawns = new List<Spawnpoint>();
        var bigmap = new Location
        {
            Base = Activator.CreateInstance<LocationBase>() with
            {
                Id = "bigmap",
                Exits = exits,
                BossLocationSpawn = bosses,
            },
            LooseLoot = new LazyLoad<LooseLoot>(
                () => new LooseLoot
                {
                    Spawnpoints = [],
                    SpawnpointsForced = forcedSpawns,
                },
                cacheValue: false),
        };
        var locationTable = CreateLocationTable(bigmap: bigmap);
        var signalCatalog = new SptLocationMapSignalCatalog(locationTable, displayNames);

        Assert.True(signalCatalog.TryGetMapsForExtract("ZB-1011", out _));
        Assert.False(signalCatalog.TryGetMapsForExtract("LateModExtract", out _));
        Assert.False(signalCatalog.TryGetMapsForBossRole("bossPartisan", out _));
        Assert.False(signalCatalog.TryGetMapsForTaskItemTpl(lateTaskItemTpl, out _));

        exits.Add(new Exit { ExfiltrationTime = default!, Id = default!, Name = "LateModExtract" });
        bosses.Add(new BossLocationSpawn { BossName = "bossPartisan", BossChance = 25 });
        forcedSpawns.Add(new Spawnpoint
        {
            Template = new SpawnpointTemplate
            {
                Id = default!,
                IsContainer = default!,
                UseGravity = default!,
                RandomRotation = default!,
                Position = default!,
                Rotation = default!,
                IsAlwaysSpawn = default!,
                IsGroupPosition = default!,
                GroupPositions = [],
                Items =
                [
                    new SptLootItem
                    {
                        Id = new MongoId("660000000000000000000d99"),
                        Template = new MongoId(lateTaskItemTpl),
                    },
                ],
            },
        });

        // Cached snapshot holds pre-mutation signals until Invalidate() is called.
        Assert.False(signalCatalog.TryGetMapsForExtract("LateModExtract", out _));

        signalCatalog.Invalidate();
        Assert.True(signalCatalog.TryGetMapsForExtract("LateModExtract", out var extractMaps));
        Assert.Equal(["bigmap"], extractMaps);
        Assert.True(signalCatalog.TryGetMapsForBossRole("bossPartisan", out var bossMaps));
        Assert.Equal(["bigmap"], bossMaps);
        Assert.True(signalCatalog.TryGetMapsForTaskItemTpl(lateTaskItemTpl, out var itemMaps));
        Assert.Equal(["bigmap"], itemMaps);

        // 4) F-50: HandbookAssetAndPriceCatalog rebuilds cleanly after .Invalidate().
        var handbookCatalog = new HandbookAssetAndPriceCatalog(templates, new ImageRouterService(), new FileUtil());
        Assert.False(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out _));

        handbookItems.Add(new HandbookItem
        {
            Id = new MongoId(lateHandbookItemTpl),
            ParentId = new MongoId(handbookCategoryId),
            Price = 42_500d,
        });
        Assert.False(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out _));

        handbookCatalog.Invalidate();
        Assert.True(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out var rebuiltMeta));
        Assert.Equal("icon_barter_valuables.png", rebuiltMeta!.IconFileName);
        Assert.Equal(42_500d, rebuiltMeta.PriceRub);
    }

    [Fact]
    public void TaskIndexProviderPriorityAndArenaFailObjectiveExclusion()
    {
        // C-01: TaskIndexProvider runs after mod PostLoad mutations (TypePriority >= PostLoad + 100_000).
        var injectable = typeof(TaskIndexProvider).GetCustomAttribute<Injectable>();
        Assert.NotNull(injectable);
        Assert.True(injectable.TypePriority >= OnLoadOrder.PostLoad + 100_000);

        // C-02: TaskContainsArenaObjectives ignores failObjectives that reference Arena when normal objectives do not.
        var nonArenaObjective = new TaskIndexObjectiveDto(
            RootConditionId: "cond-1",
            RootConditionType: "VisitPlace",
            Leaves:
            [
                new TaskIndexObjectiveLeafDto(
                    ObjectiveId: "task-1:cond-1",
                    ConditionId: "cond-1",
                    ConditionGuid: null,
                    MissingConditionGuid: false,
                    ConditionType: "VisitPlace",
                    Depth: 0,
                    Path: "root[0]",
                    Map: new MapRefDto("bigmap", "Customs", MapSource.ZoneId)),
            ]);
        var arenaObjective = new TaskIndexObjectiveDto(
            RootConditionId: "cond-fail-arena",
            RootConditionType: "CounterCreator",
            Leaves:
            [
                new TaskIndexObjectiveLeafDto(
                    ObjectiveId: "task-1:cond-fail-arena",
                    ConditionId: "cond-fail-arena",
                    ConditionGuid: null,
                    MissingConditionGuid: false,
                    ConditionType: "CounterCreator",
                    Depth: 0,
                    Path: "root[0]",
                    Map: new MapRefDto(MapConstants.ArenaId, "Arena", MapSource.ZoneId)),
            ]);

        Assert.False(TaskIndexBuilder.TaskContainsArenaObjectives([nonArenaObjective], [arenaObjective]));
        Assert.True(TaskIndexBuilder.TaskContainsArenaObjectives([arenaObjective], []));
    }

    [Fact]
    public void ObjectiveMapTablesResolvesCustomWttZonesAcrossVisitPlaceAndMultiInZone()
    {
        // C-03: Custom WTT zones in SptLocationMapSignalCatalog resolve on Visit, PlaceItem, and InZone (including multi-zone).
        var (localeCatalog, _) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["56f40101d2720b2a4d8b45d6 Name"] = "Customs",
            ["5704e3c2d2720bac5b8b4567 Name"] = "Woods",
        });
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var signals = SptLocationMapSignalCatalog.CreateForTests(
            customZoneToMaps: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["wtt_customs_bunker"] = ["bigmap"],
                ["wtt_woods_cabin"] = ["woods"],
            });
        var tables = new ObjectiveMapTables(
            TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
            signals,
            mapLocale);

        var visit = tables.ResolveVisitZoneId("wtt_customs_bunker", "task-1", "cond-1");
        Assert.Equal("bigmap", visit.Id);
        Assert.Equal(MapSource.ZoneId, visit.Source);

        var place = tables.ResolvePlaceItemZoneId("wtt_woods_cabin", "task-1", "cond-2");
        Assert.Equal("woods", place.Id);
        Assert.Equal(MapSource.ZoneId, place.Source);

        var singleInZone = tables.ResolveInZoneZoneId("wtt_customs_bunker", "task-1", "cond-3");
        Assert.Equal("bigmap", singleInZone.Id);
        Assert.Equal(MapSource.ZoneId, singleInZone.Source);

        var multiInZone = tables.ResolveInZoneZoneId("wtt_customs_bunker, wtt_woods_cabin", "task-1", "cond-4");
        Assert.Equal(MapSource.MultipleMaps, multiInZone.Source);
        Assert.NotNull(multiInZone.Ids);
        Assert.Contains("bigmap", multiInZone.Ids!);
        Assert.Contains("woods", multiInZone.Ids!);
    }

    [Fact]
    public void TaskImageResolverAndImageAssetPathResolverServeRoutedModImagesOutsideSptData()
    {
        // C-04: Routed .png/.gif quest icons outside SPT_Data/images/quest/icon/ resolve when _imagesDirectory is null,
        // and extensionless route keys resolve to valid on-disk .png files.
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-routed-img-");
        try
        {
            var pngPath = IOPath.Combine(tempDir.FullName, "custom_quest_icon.png");
            var gifPath = IOPath.Combine(tempDir.FullName, "custom_quest_anim.gif");
            File.WriteAllBytes(pngPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            File.WriteAllBytes(gifPath, [0x47, 0x49, 0x46, 0x38, 0x39, 0x61]);

            const string pngTaskId = "690000000000000000000001";
            const string gifTaskId = "690000000000000000000002";

            var templates = CreateEmptyTemplateTable();
            templates.Quests[new MongoId(pngTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(pngTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Custom PNG Task",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/custom_quest_icon.png",
            };
            templates.Quests[new MongoId(gifTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(gifTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Custom GIF Task",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/custom_quest_anim.gif",
            };

            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/quest/icon/custom_quest_icon", pngPath);
            imageRoutes.AddRoute("/files/quest/icon/custom_quest_anim", gifPath);
            var fileUtil = new FileUtil();

            var resolver = new TaskImageResolver(templates, imageRoutes, fileUtil);
            Assert.True(resolver.TryGetTaskImageFilePath(pngTaskId, out var resolvedPng));
            Assert.Equal(IOPath.GetFullPath(pngPath), resolvedPng);

            Assert.True(resolver.TryGetTaskImageFilePath(gifTaskId, out var resolvedGif));
            Assert.Equal(IOPath.GetFullPath(gifPath), resolvedGif);

            // Extensionless route key resolves to valid on-disk .png via ImageAssetPathResolver.ResolveRoute.
            var resolvedExtensionless = ImageAssetPathResolver.ResolveRoute(
                imageRoutes,
                fileUtil,
                "/files/quest/icon/custom_quest_icon",
                imagesDirectory: null);
            Assert.Equal(IOPath.GetFullPath(pngPath), resolvedExtensionless);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TraderLocaleResolverFallsBackToTradersTableNicknameAndNameWhenLocaleMissing()
    {
        // C-05: TraderLocaleResolver falls back to TradersTable Base.Nickname, then Base.Name when locale key is absent.
        const string nickTraderId = "691000000000000000000001";
        const string nameTraderId = "691000000000000000000002";

        var (localeCatalog, _) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var traders = new TradersTable
        {
            [new MongoId(nickTraderId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(nickTraderId),
                    Nickname = "  Scorpion  ",
                    Name = "Ignored First Name",
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
            [new MongoId(nameTraderId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(nameTraderId),
                    Nickname = "   ",
                    Name = "  Ghost Broker  ",
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };

        var resolver = new TraderLocaleResolver(localeCatalog, traders);
        Assert.Equal("Scorpion", resolver.GetNickname(nickTraderId));
        Assert.Equal("Ghost Broker", resolver.GetNickname(nameTraderId));
    }

    [Fact]
    public void TaskKeyCatalogOmitsLabsEntryKeycardWhenAccessKeysEmptyWhilePreservingRoomCards()
    {
        // M-01: Empty Laboratory.Base.AccessKeys omits Labs access keycard even if AccessKeysPvE still contains it,
        // preserves Labs room keycards, excludes it from GetAllKeyTemplateIds(), and changes GetContentHash().
        const string labsAccessTpl = "5c94bbff86f7747ee735c08f";
        const string labsBlackRoomTpl = "5c1d0f4986f7744bb01837fa";
        const string labsTaskId = "692000000000000000000001";

        var dto = new TaskKeyFileDto
        {
            Tasks = new Dictionary<string, List<TaskKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase)
            {
                [labsTaskId] =
                [
                    new TaskKeyFileEntryDto { Tpl = labsAccessTpl, MapId = "laboratory", Room = "Labs Entry", Optional = false },
                    new TaskKeyFileEntryDto { Tpl = labsBlackRoomTpl, MapId = "laboratory", Room = "Black Keycard Room", Optional = false },
                ],
            },
        };

        var labsRequiredTable = CreateLocationTable(
            laboratory: new Location
            {
                Base = Activator.CreateInstance<LocationBase>() with
                {
                    Id = "laboratory",
                    AccessKeys = [labsAccessTpl],
                    AccessKeysPvE = [labsAccessTpl],
                },
            });
        var labsFreeTable = CreateLocationTable(
            laboratory: new Location
            {
                Base = Activator.CreateInstance<LocationBase>() with
                {
                    Id = "laboratory",
                    AccessKeys = [],
                    AccessKeysPvE = [labsAccessTpl],
                },
            });

        var requiredCatalog = TaskKeyCatalog.CreateForTests(dto, labsRequiredTable);
        var freeCatalog = TaskKeyCatalog.CreateForTests(dto, labsFreeTable);

        Assert.Equal(2, requiredCatalog.GetEntriesForTask(labsTaskId).Count);
        Assert.Contains(labsAccessTpl, requiredCatalog.GetAllKeyTemplateIds());

        var freeEntries = freeCatalog.GetEntriesForTask(labsTaskId);
        var preserved = Assert.Single(freeEntries);
        Assert.Equal(labsBlackRoomTpl, preserved.Tpl);
        Assert.DoesNotContain(labsAccessTpl, freeCatalog.GetAllKeyTemplateIds());
        Assert.Contains(labsBlackRoomTpl, freeCatalog.GetAllKeyTemplateIds());
        Assert.NotEqual(requiredCatalog.GetContentHash(), freeCatalog.GetContentHash());
    }

    [Fact]
    public void MapExfilCatalogHandlesCooperateTipsHardcodedSuppressionInterpolationEmptyAlpinistAndCountPrecedence()
    {
        // M-02 & M-08: EXFIL_Cooperate -> EXFIL_Cooperate_PMC, suppress "TIP IS HARDCODED", suppress "Free Exit" on None,
        // suppress stale EXFIL_Cooperate on TransferItem, interpolate "{0}", empty Alpinists -> None, prefer Count over CountPVE.
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{RoublesTpl} Name"] = "Roubles",
            ["EXFIL_Cooperate_PMC"] = "Cooperate with a Scav",
            ["EXFIL_NEED_ITEM"] = "Need item: {0}",
        });

        var emptyAlpinistGlobals = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RequirementReferences = new RequirementReferences
                {
                    Alpinists = [],
                },
            },
        };

        var locationBase = Activator.CreateInstance<LocationBase>() with
        {
            Id = "reserve",
            Exits =
            [
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Scav Lands",
                    PassageRequirement = RequirementState.ScavCooperation,
                    RequirementTip = "EXFIL_Cooperate",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Hardcoded Tip Exit",
                    PassageRequirement = RequirementState.WorldEvent,
                    RequirementTip = "TIP IS HARDCODED",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Free Exit Gate",
                    PassageRequirement = RequirementState.None,
                    RequirementTip = "Free Exit",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Paid Car Stale Tip",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = RoublesTpl,
                    Count = 1000,
                    CountPVE = 5000,
                    RequirementTip = "EXFIL_Cooperate",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Item Tip Exit",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = RoublesTpl,
                    Count = 2500,
                    RequirementTip = "EXFIL_NEED_ITEM",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Cliff Descent",
                    PassageRequirement = RequirementState.Reference,
                    Id = "Alpinist",
                    EligibleForPMC = true,
                },
            ],
        };

        var exfils = SptMapExfilCatalog.ExtractExfils(locationBase, localeCatalog, displayNames, emptyAlpinistGlobals);
        var byName = exfils.ToDictionary(static e => e.ExitName, StringComparer.OrdinalIgnoreCase);

        Assert.Equal("Cooperate with a Scav", byName["Scav Lands"].RequirementTip);
        Assert.Null(byName["Hardcoded Tip Exit"].RequirementTip);
        Assert.Null(byName["Free Exit Gate"].RequirementTip);

        var paidCar = byName["Paid Car Stale Tip"];
        Assert.Equal(1000, paidCar.RequiredItemCount);
        Assert.Null(paidCar.RequirementTip);

        Assert.Equal("Need item: Roubles", byName["Item Tip Exit"].RequirementTip);

        var cliff = byName["Cliff Descent"];
        Assert.Equal("None", cliff.PassageRequirement);
        Assert.Null(cliff.Requirements);
    }

    [Fact]
    public void AcceptDelayScannerAndTreeResolverIgnoreZeroAvailableAfterWithPositiveDispersion()
    {
        // M-03: AvailableAfter = 0 with Dispersion = 7200 must emit (null, null).
        const string sourceTaskId = "693000000000000000000001";
        using var doc = JsonDocument.Parse(
            $$"""
              {
                "conditionType": "Quest",
                "target": "{{sourceTaskId}}",
                "status": [4],
                "availableAfter": 0,
                "dispersion": 7200
              }
              """);

        int? scanMin = null;
        int? scanMax = null;
        TaskConditionTreeScanner.ScanForAcceptDelayRanges(
            doc.RootElement,
            (min, max) =>
            {
                scanMin = min;
                scanMax = max;
            });
        Assert.Null(scanMin);
        Assert.Null(scanMax);

        var requirements = new[]
        {
            new TaskStartRequirementDto(
                Kind: "Task",
                TaskId: sourceTaskId,
                Statuses: [4],
                AvailableAfterSecondsMin: 0,
                AvailableAfterSecondsMax: 7200),
        };
        var (treeMin, treeMax) = TaskIndexTreeBuilder.ResolveAvailableAfterSecondsRange(requirements, sourceTaskId);
        Assert.Null(treeMin);
        Assert.Null(treeMax);
    }

    [Fact]
    public void ProgressionMetadataAndMetaPayloadExposeCustomFleaMinLevelAndTraderPurchasesAreFir()
    {
        // M-04 & M-09: SptProgressionMetadataProvider & RaidBoardUiMetadataHelper.BuildMetaPayload expose
        // custom fleaMarketMinLevel and traderPurchasesAreFoundInRaid.
        RaidBoardUiMetadataHelper.InvalidateCache();
        var globals = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RagFair = Activator.CreateInstance<SPTarkov.Server.Core.Models.Spt.Tables.Globals.RagfairGlobals>() with { MinUserLevel = 25 },
            },
        };
        var traderConfig = new TraderConfig { PurchasesAreFoundInRaid = true, Fence = null! };
        var metadata = new SptProgressionMetadataProvider(globals, new TradersTable(), traderConfig);

        Assert.Equal(25, metadata.GetFleaMarketMinLevel());
        Assert.True(metadata.GetTraderPurchasesAreFoundInRaid());

        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
            modVersion: "1.0.0",
            tree: CreateEmptyTree("idx-meta-m04-m09"),
            indexState: new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null),
            mapLocale: new MapLocaleResolver(localeCatalog),
            traderLocale: new TraderLocaleResolver(localeCatalog),
            traderAvatars: new TraderAvatarResolver(new TradersTable(), new ImageRouterService(), new FileUtil()),
            displayNameResolver: displayNames,
            progressionMetadata: metadata);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(25, doc.RootElement.GetProperty("fleaMarketMinLevel").GetInt32());
        Assert.True(doc.RootElement.GetProperty("traderPurchasesAreFoundInRaid").GetBoolean());
    }

    [Fact]
    public void HideoutProductionCatalogPreservesCustomSpeedWithoutFuelGpuBoostAndProductionLimitCount()
    {
        // M-05a / M-10: HideoutProductionCatalogFileService preserves GeneratorSpeedWithoutFuel = 0 and 1.5,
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

    [Fact]
    public void HideoutSnapshotHandlesNonElectricLavatoryZeroFuelPauseZeroReqStageBitcoinFarmAndWaterCollector()
    {
        // M-05a, M-05b, M-06, M-10: Lavatory (needsFuel=false) stays unpaused at 1.0x when generator OFF;
        // electric Workbench pauses when GeneratorSpeedWithoutFuel == 0; 0-requirement stage sets CanUpgradeNow = true;
        // Bitcoin Farm applies GPU boost + live BitcoinTime + pauses on power-off / 0 GPUs / full buffer + reports Products count;
        // Water Collector pauses when no active Water Filter is slotted.
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        const HideoutAreas lavatoryArea = (HideoutAreas)2;
        const string lavatoryCraftId = "700000000000000000000601";
        const string electricCraftId = "700000000000000000000602";
        const string btcRecipeId = "5d5c205bd582a50d042a3c0e";
        const string waterRecipeId = "5d5589c1f934db045e6c5492";
        const string btcTpl = "59faff1d86f7746c51718c9c";
        const string waterTpl = "5d1b33a686f7742523398398";

        var jsonUtil = CreateJsonUtil();
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // Part 1: Generator OFF with GeneratorSpeedWithoutFuel == 0 -> Lavatory runs at 1.0x, Workbench pauses,
        // 0-req Security stage CanUpgradeNow == true, Bitcoin Farm pauses on power-off.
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

        var offSnap = CreateHideoutProvider(offHideout, offPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var securityArea = Assert.Single(offSnap.Areas, static a => a.Type == (int)HideoutAreas.Security);
        Assert.True(securityArea.CanUpgradeNow);

        var offCrafts = offSnap.ActiveCrafts!.ToDictionary(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase);
        Assert.False(offCrafts[lavatoryCraftId].IsPaused);
        Assert.Equal(nowUnix + 600L, offCrafts[lavatoryCraftId].CompleteTimeUnix);
        Assert.True(offCrafts[electricCraftId].IsPaused);
        Assert.True(offCrafts[btcRecipeId].IsPaused);

        // Part 2: Generator ON with 3 GPUs (rate = 1 + 2 * 0.5 = 2.0x), live BitcoinTime = 3600, Progress = 600 ->
        // remaining = 3000 -> wall remaining = 1500s; 1 Product ready -> IsReadyToCollect = true, Count = 1;
        // Water Collector Lv3 with empty Slots -> paused.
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

        var onSnap = CreateHideoutProvider(onHideout, onPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var onCrafts = onSnap.ActiveCrafts!.ToDictionary(static c => c.RecipeId, StringComparer.OrdinalIgnoreCase);

        var btcActive = onCrafts[btcRecipeId];
        Assert.False(btcActive.IsPaused);
        Assert.Equal(nowUnix + 1500L, btcActive.CompleteTimeUnix);
        Assert.True(btcActive.IsReadyToCollect);
        Assert.Equal(1, btcActive.Count);

        Assert.True(onCrafts[waterRecipeId].IsPaused);

        // Part 3: Bitcoin Farm pauses with 0 GPUs, and pauses when buffer is full (3/3 Products).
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
        var zeroGpuSnap = CreateHideoutProvider(onHideout, zeroGpuPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        Assert.True(Assert.Single(zeroGpuSnap.ActiveCrafts!).IsPaused);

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
        var fullBufferSnap = CreateHideoutProvider(onHideout, fullBufferPmc, ProfileAId, "standard", jsonUtil).Build(ProfileAId);
        var fullBtc = Assert.Single(fullBufferSnap.ActiveCrafts!);
        Assert.True(fullBtc.IsPaused);
        Assert.True(fullBtc.IsReadyToCollect);
        Assert.Equal(3, fullBtc.Count);
    }

    [Fact]
    public void UnlockedByDefaultTradersUnlockLockedJaegerRefAndMissingCustomTradersInStatusAndHideout()
    {
        // M-07: TraderBase.UnlockedByDefault == true unlocks Jaeger/Ref (even if profile TradersInfo has Unlocked=false)
        // and synthesizes missing custom traders in both ProfileTaskStatusSnapshotProvider and ProfileHideoutProgressSnapshotProvider.
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        const HideoutAreas lavatoryArea = (HideoutAreas)2;
        const string jaegerId = "5c0647fdd443bc2504c2d371";
        const string refId = "6617beeaa9cfa777ca915b7c";
        const string customTraderId = "694000000000000000000001";

        var tradersTable = new TradersTable
        {
            [new MongoId(jaegerId)] = new Trader { Base = new TraderBase { Id = new MongoId(jaegerId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            [new MongoId(refId)] = new Trader { Base = new TraderBase { Id = new MongoId(refId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            [new MongoId(customTraderId)] = new Trader { Base = new TraderBase { Id = new MongoId(customTraderId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
        };

        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "TraderUnlock", Side = "Usec", Level = 15, GameVersion = "standard" },
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [new MongoId(jaegerId)] = new TraderInfo { Unlocked = false, Disabled = false, LoyaltyLevel = 1 },
                [new MongoId(refId)] = new TraderInfo { Unlocked = false, Disabled = false, LoyaltyLevel = 1 },
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas = [new BotHideoutArea { Type = lavatoryArea, Level = 0 }],
            },
        };

        var tempDir = Directory.CreateTempSubdirectory("nrc-wave2-trader-unlock-");
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var profile = new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                CharacterData = new Characters { PmcData = pmc },
            };
            var profileResolver = CreateProfileResolver(logger, IOPath.Combine(tempDir.FullName, "sel.json"), profile);
            var taskIndexProvider = CreatePreloadedTaskIndexProvider(CreateEmptyTree("idx-m07"), tempDir.FullName, jsonUtil, logger);

            var statusProvider = new ProfileTaskStatusSnapshotProvider(
                profileResolver: profileResolver,
                taskIndexProvider: taskIndexProvider,
                statusVersionCache: new TaskStatusVersionCache(),
                snapshotCache: new RaidBoardSnapshotCache(),
                tradersTable: tradersTable);
            var statusSnap = statusProvider.BuildStatusSnapshot(ProfileAId);
            Assert.NotNull(statusSnap.Traders);
            var byTrader = statusSnap.Traders.ToDictionary(static t => t.TraderId, StringComparer.OrdinalIgnoreCase);
            Assert.True(byTrader[jaegerId].Unlocked);
            Assert.True(byTrader[refId].Unlocked);
            Assert.True(byTrader[customTraderId].Unlocked);
            Assert.Equal(1, byTrader[customTraderId].LoyaltyLevel);

            var hideout = CreateHideoutTable();
            hideout.Areas!.Add(new HideoutArea
            {
                NeedsFuel = default!,
                IsTakeFromSlotLocked = default!,
                CraftGivesExperience = default!,
                DisplayLevel = default!,
                EnableAreaRequirements = default!,
                Id = new MongoId("600000000000000000000701"),
                Type = lavatoryArea,
                IsEnabled = true,
                Requirements = [],
                Stages = new Dictionary<string, Stage>
                {
                    ["0"] = Activator.CreateInstance<Stage>() with { Requirements = [] },
                    ["1"] = Activator.CreateInstance<Stage>() with
                    {
                        Requirements =
                        [
                            new StageRequirement { Type = "TraderUnlock", TraderId = jaegerId },
                            new StageRequirement { Type = "TraderUnlock", TraderId = customTraderId },
                        ],
                    },
                },
            });

            var hideoutSnap = CreateHideoutProvider(hideout, pmc, ProfileAId, "standard", jsonUtil, tradersTable: tradersTable)
                .Build(ProfileAId);
            var lavatory = Assert.Single(hideoutSnap.Areas, static a => a.Type == (int)lavatoryArea);
            Assert.True(lavatory.CanUpgradeNow);
            Assert.All(lavatory.NextStage!.Requirements, static r => Assert.True(r.IsMet));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void SvmInfiniteKeysWithZeroMaxUsesAndPositiveUsageCountAreTreatedAsUnlimited()
    {
        // M-11: SptItemTemplateCatalog treats MaximumNumberOfUsage == 0 as unlimited (MaxUses == null),
        // even when a key instance in inventory already has NumberOfUsages > 0.
        const string stashRoot = "660000000000000000000001";
        const string equipmentRoot = "660000000000000000000002";
        const string pouchId = "660000000000000000000003";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(Dorm206KeyTpl)] = new TemplateItem
        {
            Id = new MongoId(Dorm206KeyTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { MaximumNumberOfUsage = 0 },
        };

        var itemCatalog = new SptItemTemplateCatalog(templates);
        Assert.False(itemCatalog.TryGetKeyMaxUses(Dorm206KeyTpl, out _));

        var pmc = CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 15, stashUsedCount: null);
        var tracked = new HashSet<string>([Dorm206KeyTpl], StringComparer.OrdinalIgnoreCase);
        var keyStatus = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(pmc),
            tracked,
            itemCatalog));

        Assert.Null(keyStatus.MaxUses);
        Assert.Null(keyStatus.RemainingUses);
        Assert.Equal(1, keyStatus.InPouchCount);
        Assert.Equal(0, keyStatus.ExhaustedCount);
    }

    private sealed class DualFuelPropertyProbe
    {
        public bool? NeedFuelForAllProductionTime { get; init; }

        public bool? needFuelForAllProductionTime { get; init; }
    }

    private static PmcData CreateKeyPmc(
        string stashRoot,
        string equipmentRoot,
        string pouchId,
        int pouchUsedCount,
        int? stashUsedCount)
    {
        var items = new List<SptItem>
        {
            new() { Id = new MongoId(stashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
            new() { Id = new MongoId(equipmentRoot), Template = new MongoId("55d7217a4bdc2d86028b456d") },
            new() { Id = new MongoId(pouchId), Template = new MongoId("5857a8bc2459772bad15db29"), ParentId = equipmentRoot, SlotId = "SecuredContainer" },
            new()
            {
                Id = new MongoId("660000000000000000000501"),
                Template = new MongoId(Dorm206KeyTpl),
                ParentId = pouchId,
                SlotId = "main",
                Upd = new Upd { Key = new UpdKey { NumberOfUsages = pouchUsedCount } },
            },
        };

        if (stashUsedCount.HasValue)
        {
            items.Add(new SptItem
            {
                Id = new MongoId("660000000000000000000502"),
                Template = new MongoId(Dorm206KeyTpl),
                ParentId = stashRoot,
                SlotId = "hideout",
                Upd = new Upd { Key = new UpdKey { NumberOfUsages = stashUsedCount.Value } },
            });
        }

        return new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(stashRoot),
                Equipment = new MongoId(equipmentRoot),
                Items = items,
            },
        };
    }

    private static QuestHelper CreateQuestHelperWithTemplates(TemplateTable templates, QuestConfig questConfig)
        => new(
            TestLoggerFactory.Create<QuestHelper>(),
            templates,
            new TimeUtil(),
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            questConfig,
            null!,
            null!,
            null!);

    private static TaskIndexTaskDto CreateSimpleIndexTask(
        string taskId,
        int? minLevel,
        IReadOnlyList<string>? prereqIds = null)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            NameLocaleKey: null,
            Name: taskId,
            TraderId: PraporId,
            TraderName: "Prapor",
            DbLocation: "any",
            DisplayLocation: new TaskDisplayLocationDto("AnyLocation"),
            MinLevel: minLevel,
            StartRequirements: [],
            RequiredSide: "any",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            Links: (prereqIds ?? []).Select(static id => new TaskLinkDto(TaskLinkKinds.Prerequisite, id, [4])).ToArray(),
            Status: 0,
            ObjectiveRootCount: 0,
            ObjectiveLeafCount: 0,
            Objectives: [],
            FailObjectives: [],
            FailRules: []);

    private static TaskBranchDto CreateSimpleTreeTask(string taskId, IReadOnlyList<TaskLinkDtoV2> unlockedBy)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            Title: taskId,
            TraderId: PraporId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteTaskIds: unlockedBy.Select(static l => l.SourceTaskId).ToArray(),
            StartRequirements: [],
            StartingItems: [],
            Rewards: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: unlockedBy,
            LinkedOtherTraderTasks: [],
            Objectives: [],
            FailConditions: [],
            FailRules: []);

    private static TaskIndexProvider CreatePreloadedTaskIndexProvider(
        TaskTreeIndexResponseDto tree,
        string tempDirectory,
        JsonUtil jsonUtil,
        ISptLogger<NyxRaidCompanionMod> logger)
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNames,
            traderLocale,
            hideoutLocale,
            new SkillDisplayNameResolver(displayNames));
        var taskConfig = CreateEmptyQuestConfig();
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);

        var runtimeState = new TaskIndexRuntimeState();
        var builder = new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: new ProfileSelectionService(
                static () => new Dictionary<MongoId, SptProfile>(),
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, IOPath.Combine(tempDirectory, "empty-sel.json"))),
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDirectory, "vis.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: new SptTaskConfigProvider(taskConfig),
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(taskConfig)),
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

        var pipeline = new TaskIndexBuildPipeline(runtimeState, builder, null!, logger);
        var warmup = new TaskIndexWarmupService(runtimeState, pipeline, logger);
        var provider = new TaskIndexProvider(runtimeState, pipeline, warmup);

        var indexDto = new TaskIndexResponseDto(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: tree.IndexVersion,
            GeneratedAtUtc: tree.GeneratedAtUtc,
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(tree.Stats.TaskCount, 0, tree.Stats.LeafCount),
            Tasks: []);

        var usecStandardSignature = builder.GetCurrentFilterSignature("usec|standard");
        runtimeState.StoreSuccessfulBuild(indexDto, tree.IndexVersion, usecStandardSignature);
        runtimeState.StoreTree(usecStandardSignature, tree.IndexVersion, tree);
        return provider;
    }

    private static ProfileHideoutProgressSnapshotProvider CreateHideoutProvider(
        HideoutTable hideout,
        PmcData pmc,
        string profileId,
        string edition,
        JsonUtil jsonUtil,
        TemplateTable? templateTable = null,
        RaidBoardSnapshotCache? snapshotCache = null,
        TradersTable? tradersTable = null)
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
        var saveServer = new SaveServer(null!, [], null!, null!, null!, null!, TestLoggerFactory.Create<SaveServer>(), null!);
        saveServer.AddProfile(sptProfile);

        var profileHelper = new ProfileHelper(
            TestLoggerFactory.Create<ProfileHelper>(),
            null!,
            null!,
            null!,
            saveServer,
            null!,
            new TimeUtil(),
            null!,
            null!);
        var profileResolver = new SelectedPmcProfileResolver(
            new ProfileSelectionService(profileHelper, new ActiveProfileTracker(null!), new SelectedProfileStore(logger)));

        var effectiveTemplates = templateTable ?? CreateEmptyTemplateTable();
        var (localeCatalog, display) = CreateLocalizationStack(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["hideout_area_2_name"] = "Lavatory",
                ["hideout_area_10_name"] = "Workbench",
                [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
                [$"{SalewaTpl} Name"] = "Salewa first aid kit",
                [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
                [$"{WeaponAk74Tpl} Name"] = "Kalashnikov AK-74N",
            },
            effectiveTemplates);
        var itemCatalog = new SptItemTemplateCatalog(effectiveTemplates);

        return new ProfileHideoutProgressSnapshotProvider(
            profileResolver,
            new HideoutCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            display,
            new FirInventoryCounter(),
            new SkillDisplayNameResolver(display),
            snapshotCache ?? new RaidBoardSnapshotCache(),
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            taskIndexProvider: null,
            saveServer: saveServer,
            itemTemplateCatalog: itemCatalog,
            tradersTable: tradersTable);
    }

    private static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames) CreateLocalizationStack(
        IReadOnlyDictionary<string, string> englishEntries,
        TemplateTable? templates = null)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var dict = new GlobalLocaleDictionary();
        foreach (var (k, v) in englishEntries)
        {
            dict[k] = v;
        }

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
                TestLoggerFactory.Create<LocaleService>(),
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var itemCatalog = new SptItemTemplateCatalog(templates ?? CreateEmptyTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            new TaskLocaleTextResolver(localeCatalog),
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNames);
    }

    private static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
        string selectionPath,
        params SptProfile[] profiles)
    {
        var saveServer = new SaveServer(null!, [], null!, null!, null!, null!, TestLoggerFactory.Create<SaveServer>(), null!);
        foreach (var profile in profiles)
        {
            saveServer.AddProfile(profile);
        }

        var profileHelper = new ProfileHelper(
            TestLoggerFactory.Create<ProfileHelper>(),
            null!,
            null!,
            null!,
            saveServer,
            null!,
            new TimeUtil(),
            null!,
            null!);
        return new SelectedPmcProfileResolver(
            new ProfileSelectionService(
                profileHelper,
                new ActiveProfileTracker(new ProfileActivityService(new TimeUtil(), saveServer)),
                new SelectedProfileStore(logger, selectionPath)));
    }

    private static LocationTable CreateLocationTable(
        Location? bigmap = null,
        Location? woods = null,
        Location? laboratory = null)
        => new()
        {
            Lighthouse2 = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            Bigmap = bigmap ?? new Location(),
            Develop = new Location(),
            Factory4Day = new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = laboratory ?? new Location(),
            Lighthouse = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = woods ?? new Location(),
            Sandbox = new Location(),
            SandboxHigh = new Location(),
            Base = new LocationsBase { Paths = [] },
        };

    private static HideoutTable CreateHideoutTable(HideoutSettingsBase? settings = null)
        => new()
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData
            {
                Recipes = [],
                ScavRecipes = [],
                CultistRecipes = [],
            },
            Settings = settings ?? null!,
            Qte = [],
        };

    private static HideoutProduction CreateRecipe(
        string id,
        HideoutAreas areaType,
        string endProductTpl,
        int count = 1,
        double productionTime = 0d,
        bool locked = false,
        bool needFuelForAllProductionTime = false,
        List<Requirement>? requirements = null)
        => new()
        {
            Id = new MongoId(id),
            AreaType = areaType,
            Requirements = requirements ?? [],
            EndProduct = new MongoId(endProductTpl),
            Count = count,
            ProductionTime = productionTime,
            Continuous = false,
            Locked = locked,
            IsCodeProduction = false,
            IsEncoded = false,
            NeedFuelForAllProductionTime = needFuelForAllProductionTime,
            ProductionLimitCount = 0,
        };

    private static QuestConfig CreateEmptyQuestConfig()
        => new()
        {
            WithheldQuests = [],
            HiddenVariableGates = [],
            MailRedeemTimeHours = [],
            UsecOnlyQuests = [],
            BearOnlyQuests = [],
            ProfileBlacklist = [],
            ProfileWhitelist = [],
            RepeatableQuestTemplates = null!,
            ShowNonSeasonalEventQuests = false,
            EventQuests = [],
            RepeatableQuests = [],
            LocationIdMap = [],
        };

    private static TemplateTable CreateEmptyTemplateTable(
        List<Achievement>? achievements = null,
        HandbookBase? handbook = null)
        => new()
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = handbook ?? null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = achievements ?? [],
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

    private static TaskTreeIndexResponseDto CreateEmptyTree(string version)
        => new(
            ApiVersion: RaidBoardVersions.ApiVersion,
            IndexVersion: version,
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);

    private static JsonUtil CreateJsonUtil()
        => new([new SptJsonConverterRegistrator()]);
}
