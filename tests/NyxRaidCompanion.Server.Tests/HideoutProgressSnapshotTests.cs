using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class HideoutProgressSnapshotTests
{
    private const string ProfileId = "111111111111111111111111";
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string DollarsTpl = "5696686a4bdc2da3298b456a";
    private const string NonFirItemTpl = "57347b8b24597737dd42e192";
    private const string FirItemTpl = "5e2af2bc86f7746d3f3c33fc";
    private const string ToolTpl = "590c2e1186f77425357b6124";
    private const string EndProductTpl = "59faff1d86f7746c51718c9c";
    private const string ScavLootTpl = "5d1b376e86f774252519444e";

    [Fact]
    public void FirInventoryCounterCountsTotalAndFirStacksAndGuardsOverflow()
    {
        var counter = new FirInventoryCounter();
        var items = new object[]
        {
            new TestItemTemplate { Template = RoublesTpl, Upd = new TestUpd { StackObjectsCount = 1_500_000_000L, SpawnedInSession = false } },
            new TestItemUnderscoreTpl { _tpl = RoublesTpl, Upd = new TestUpd { StackObjectsCount = 1_500_000_000L, SpawnedInSession = false } },
            new TestItemPascalTpl { Tpl = FirItemTpl, Upd = new TestUpd { StackObjectsCount = 2, SpawnedInSession = true } },
            new TestItemLowerTpl { tpl = FirItemTpl, Upd = new TestUpd { StackObjectsCount = 3, SpawnedInSession = false } },
            new TestItemLowerTpl { tpl = NonFirItemTpl, Upd = null },
        };

        var (totalByTpl, firByTpl) = counter.CountStacksByTpl(items);
        var relevant = new[] { RoublesTpl, FirItemTpl.ToUpperInvariant() }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        var filtered = counter.CountStacksByTpl(items, relevant);
        Assert.Equal(totalByTpl.Where(pair => relevant.Contains(pair.Key)), filtered.TotalByTpl);
        Assert.Equal(firByTpl.Where(pair => relevant.Contains(pair.Key)), filtered.FirByTpl);

        Assert.Equal(int.MaxValue, totalByTpl[RoublesTpl]);
        Assert.False(firByTpl.ContainsKey(RoublesTpl));
        Assert.Equal(5, totalByTpl[FirItemTpl]);
        Assert.Equal(2, firByTpl[FirItemTpl]);
        Assert.Equal(1, totalByTpl[NonFirItemTpl]);
        Assert.False(firByTpl.ContainsKey(NonFirItemTpl));
    }

    [Fact]
    public void SnapshotEvaluatesNonFirItemsAreaTypeUpgradeReadyCompleteTimePolicyCraftsAndActiveCrafts()
    {
        var hideout = CreateHideoutTable();

        // Area 1: Heating (level 0 -> next stage 1 requires non-FIR Roubles + non-FIR item; both met -> CanUpgradeNow = true)
        hideout.Areas!.Add(CreateArea(
            id: "600000000000000000000001",
            type: HideoutAreas.Heating,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(
                    description: "Heating Lv1",
                    constructionTime: 3600.4d,
                    requirements:
                    [
                        new StageRequirement
                        {
                            Type = "Item",
                            TemplateId = new MongoId(RoublesTpl),
                            Count = 25000,
                            IsSpawnedInSession = false,
                        },
                        new StageRequirement
                        {
                            Type = "Item",
                            TemplateId = new MongoId(NonFirItemTpl),
                            Count = 2,
                            // Omitted IsSpawnedInSession must default to false (non-FIR)!
                        },
                    ]),
            }));

        // Area 2: Workbench (level 1, constructing with completeTime, next stage 2 requires Area Heating Lv1 + FIR item)
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000002",
            type: HideoutAreas.Workbench,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(description: "Workbench Lv1"),
                ["2"] = CreateStage(
                    description: "Workbench Lv2",
                    constructionTime: 7200d,
                    requirements:
                    [
                        new StageRequirement
                        {
                            Type = "Area",
                            AreaType = (int)HideoutAreas.Heating,
                            RequiredLevel = 1,
                        },
                        new StageRequirement
                        {
                            Type = "Item",
                            TemplateId = new MongoId(FirItemTpl),
                            Count = 3,
                            IsSpawnedInSession = true,
                        },
                    ]),
            }));

        // Area 3: Security (level 0 -> stage 1 has 0 requirements -> CanUpgradeNow must stay false)
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000003",
            type: HideoutAreas.Security,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(description: "Security Lv1"),
            }));

        // Area 4: Child area (must be excluded from player-facing areas and FIR policy)
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000004",
            type: HideoutAreas.WeaponStandSecondary,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(description: "Child"),
            },
            parentArea: new MongoId("600000000000000000000001")));

        const string normalRecipeId = "700000000000000000000001";
        const string continuousRecipeId = "700000000000000000000002";
        const string lockedRecipeId = "700000000000000000000003";
        const string scavRecipeId = "700000000000000000000004";
        const string cultistRecipeId = "700000000000000000000005";
        const string finishedInactiveRecipeId = "700000000000000000000006";

        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: normalRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: EndProductTpl,
            count: 2,
            productionTime: 1800d,
            continuous: false,
            locked: false,
            requirements:
            [
                new Requirement { Type = "Area", AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2 },
                new Requirement { Type = "QuestComplete", QuestId = new MongoId("aaaaaaaaaaaaaaaaaaaaaaaa") },
                new Requirement { Type = "Tool", TemplateId = new MongoId(ToolTpl) },
                new Requirement { Type = "Item", TemplateId = new MongoId(NonFirItemTpl), Count = 2, IsSpawnedInSession = false },
                new Requirement { Type = "Item", TemplateId = new MongoId(FirItemTpl), Count = 1, IsSpawnedInSession = true },
            ]));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: continuousRecipeId,
            areaType: HideoutAreas.BitcoinFarm,
            endProductTpl: EndProductTpl,
            count: 1,
            productionTime: 3600d,
            continuous: true,
            locked: false));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: lockedRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: EndProductTpl,
            count: 1,
            productionTime: 600d,
            continuous: false,
            locked: true));
        hideout.Production.ScavRecipes!.Add(new ScavRecipe
        {
            Id = new MongoId(scavRecipeId),
            ProductionTime = 5400d,
            Requirements = [],
            EndProducts = null!,
        });
        hideout.Production.CultistRecipes!.Add(new CultistRecipe
        {
            Id = new MongoId(cultistRecipeId),
        });

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var workbenchCompleteTime = (int)(nowUnix + 1000);
        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "Tester", Side = "Usec", Level = 15 },
            Inventory = new BotBaseInventory
            {
                Items =
                [
                    new Item { Id = new MongoId("800000000000000000000001"), Template = new MongoId(RoublesTpl), Upd = new Upd { StackObjectsCount = 50000, SpawnedInSession = false } },
                    // 1 non-FIR + 1 FIR = 2 total for NonFirItemTpl (proving non-FIR requirements count both FIR and non-FIR stacks)
                    new Item { Id = new MongoId("800000000000000000000002"), Template = new MongoId(NonFirItemTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false } },
                    new Item { Id = new MongoId("800000000000000000000006"), Template = new MongoId(NonFirItemTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                    new Item { Id = new MongoId("800000000000000000000003"), Template = new MongoId(FirItemTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                    new Item { Id = new MongoId("800000000000000000000004"), Template = new MongoId(FirItemTpl), Upd = new Upd { StackObjectsCount = 4, SpawnedInSession = false } },
                    new Item { Id = new MongoId("800000000000000000000005"), Template = new MongoId(ToolTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false } },
                ],
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Heating, Level = 0, Constructing = false, CompleteTime = 9999 },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 1, Constructing = true, CompleteTime = workbenchCompleteTime },
                    new BotHideoutArea { Type = HideoutAreas.Security, Level = 0, Constructing = false, CompleteTime = 0 },
                ],
                Production = new Dictionary<MongoId, Production?>
                {
                    // Active Workbench craft whose timer already expired (ready to collect even if SptIsComplete == false)
                    [new MongoId(normalRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(normalRecipeId),
                        StartTimestamp = nowUnix - 2000,
                        ProductionTime = 1800,
                        InProgress = true,
                        SptIsComplete = false,
                        Products = [],
                    },
                    // Continuous Bitcoin Farm craft (must be flagged IsContinuous = true and omitted from CraftRecipes)
                    [new MongoId(continuousRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(continuousRecipeId),
                        StartTimestamp = nowUnix - 600,
                        ProductionTime = 3600,
                        InProgress = true,
                        SptIsComplete = false,
                        SptIsContinuous = true,
                        Products = [],
                    },
                    // Scav Case running in progress (empty Products -> localized Scav Case label)
                    [new MongoId(scavRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(scavRecipeId),
                        StartTimestamp = nowUnix - 100,
                        ProductionTime = 5400,
                        InProgress = true,
                        SptIsComplete = false,
                        SptIsScavCase = true,
                        Products = [],
                    },
                    // Cultist Circle complete with rolled Products[0] fallback
                    [new MongoId(cultistRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(cultistRecipeId),
                        StartTimestamp = nowUnix - 22000,
                        ProductionTime = 21600,
                        InProgress = false,
                        SptIsComplete = true,
                        SptIsCultistCircle = true,
                        Products =
                        [
                            new Item
                            {
                                Id = new MongoId("800000000000000000000099"),
                                Template = new MongoId(ScavLootTpl),
                                Upd = new Upd { StackObjectsCount = 3 },
                            },
                        ],
                    },
                    // Inactive craft must be filtered out
                    [new MongoId(finishedInactiveRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(finishedInactiveRecipeId),
                        StartTimestamp = nowUnix,
                        ProductionTime = 1800,
                        InProgress = false,
                        SptIsComplete = false,
                        AvailableForFinish = false,
                        Products = [],
                    },
                },
            },
        };

        var jsonUtil = CreateJsonUtil();
        using var temp = new TempTestDirectory();
        var provider = CreateProvider(temp, hideout, pmc, jsonUtil);
        var response = provider.Build(ProfileId);

        Assert.Equal(3, response.Areas.Count);
        Assert.Equal("mixed", response.HideoutFirPolicy);

        var heating = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Heating);
        Assert.Null(heating.CompleteTimeUnix); // not constructing -> must omit CompleteTimeUnix even if CompleteTime > 0
        Assert.True(heating.CanUpgradeNow);
        Assert.NotNull(heating.NextStage);
        Assert.Equal(3600, heating.NextStage!.ConstructionTimeSeconds);
        var roublesReq = Assert.Single(heating.NextStage.Requirements, r => r.TemplateId == RoublesTpl);
        Assert.False(roublesReq.RequiresFoundInRaid);
        Assert.Equal(50000, roublesReq.Current);
        Assert.True(roublesReq.IsMet);
        var nonFirReq = Assert.Single(heating.NextStage.Requirements, r => r.TemplateId == NonFirItemTpl);
        Assert.False(nonFirReq.RequiresFoundInRaid);
        Assert.Equal(2, nonFirReq.Current);
        Assert.True(nonFirReq.IsMet);

        var workbench = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Workbench);
        Assert.True(workbench.IsConstructing);
        Assert.Equal(workbenchCompleteTime, workbench.CompleteTimeUnix);
        Assert.False(workbench.CanUpgradeNow);
        Assert.Equal(7200, workbench.NextStage!.ConstructionTimeSeconds);
        var areaReq = Assert.Single(workbench.NextStage.Requirements, r => r.Kind == "Area");
        Assert.Equal((int)HideoutAreas.Heating, areaReq.AreaType);
        Assert.Equal(1, areaReq.Required);
        Assert.Equal(0, areaReq.Current);
        Assert.False(areaReq.IsMet);
        Assert.False(areaReq.RequiresFoundInRaid);
        var firReq = Assert.Single(workbench.NextStage.Requirements, r => r.TemplateId == FirItemTpl);
        Assert.True(firReq.RequiresFoundInRaid);
        Assert.Equal(1, firReq.Current); // only 1 FIR in stash despite 4 non-FIR
        Assert.False(firReq.IsMet);

        var security = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Security);
        Assert.True(security.CanUpgradeNow); // 0 requirements
        Assert.Null(security.NextStage!.ConstructionTimeSeconds);

        Assert.NotNull(response.CraftRecipes);
        var recipe = Assert.Single(response.CraftRecipes!); // continuous, locked, scav & cultist filtered out
        Assert.Equal(normalRecipeId, recipe.RecipeId);
        Assert.Equal((int)HideoutAreas.Workbench, recipe.AreaType);
        Assert.Equal("Workbench", recipe.AreaName);
        Assert.Equal(2, recipe.RequiredAreaLevel);
        Assert.Equal(EndProductTpl, recipe.EndProductTpl);
        Assert.Equal("Physical Bitcoin", recipe.EndProductLabel);
        Assert.Equal(2, recipe.Count);
        Assert.Equal(1800, recipe.ProductionTimeSeconds);
        Assert.Equal(["aaaaaaaaaaaaaaaaaaaaaaaa"], recipe.RequiredTaskIds);
        Assert.Equal(3, recipe.Ingredients.Count);

        var toolIng = Assert.Single(recipe.Ingredients, i => i.IsTool);
        Assert.Equal(ToolTpl, toolIng.TemplateId);
        Assert.Equal(1, toolIng.Count);
        Assert.False(toolIng.RequiresFoundInRaid);
        Assert.Equal(1, toolIng.InStashCount);

        var firIng = Assert.Single(recipe.Ingredients, i => i.TemplateId == FirItemTpl);
        Assert.False(firIng.IsTool);
        Assert.True(firIng.RequiresFoundInRaid);
        Assert.Equal(1, firIng.InStashCount);

        var nonFirIng = Assert.Single(recipe.Ingredients, i => i.TemplateId == NonFirItemTpl);
        Assert.False(nonFirIng.IsTool);
        Assert.False(nonFirIng.RequiresFoundInRaid);
        Assert.Equal(2, nonFirIng.InStashCount);

        Assert.NotNull(response.ActiveCrafts);
        Assert.Equal(4, response.ActiveCrafts!.Count);

        var activeNormal = Assert.Single(response.ActiveCrafts, c => c.RecipeId == normalRecipeId);
        Assert.Equal((int)HideoutAreas.Workbench, activeNormal.AreaType);
        Assert.Equal("Workbench", activeNormal.AreaName);
        Assert.Equal(EndProductTpl, activeNormal.EndProductTpl);
        Assert.Equal("Physical Bitcoin", activeNormal.ProductLabel);
        Assert.Equal(2, activeNormal.Count);
        Assert.Equal((nowUnix - 2000) + 1800, activeNormal.CompleteTimeUnix);
        Assert.True(activeNormal.IsReadyToCollect);
        Assert.False(activeNormal.IsContinuous);
        Assert.False(activeNormal.IsScavCase);
        Assert.False(activeNormal.IsCultistCircle);

        var activeContinuous = Assert.Single(response.ActiveCrafts, c => c.RecipeId == continuousRecipeId);
        Assert.Equal((int)HideoutAreas.BitcoinFarm, activeContinuous.AreaType);
        Assert.Equal(EndProductTpl, activeContinuous.EndProductTpl);
        Assert.Equal((nowUnix - 600) + 3600, activeContinuous.CompleteTimeUnix);
        Assert.False(activeContinuous.IsReadyToCollect);
        Assert.True(activeContinuous.IsContinuous);
        Assert.False(activeContinuous.IsScavCase);
        Assert.False(activeContinuous.IsCultistCircle);

        var activeScav = Assert.Single(response.ActiveCrafts, c => c.RecipeId == scavRecipeId);
        Assert.Equal((int)HideoutAreas.ScavCase, activeScav.AreaType);
        Assert.Equal("Scav Case", activeScav.AreaName);
        Assert.Null(activeScav.EndProductTpl);
        Assert.Equal("Scav Case", activeScav.ProductLabel);
        Assert.Equal((nowUnix - 100) + 5400, activeScav.CompleteTimeUnix);
        Assert.False(activeScav.IsReadyToCollect);
        Assert.False(activeScav.IsContinuous);
        Assert.True(activeScav.IsScavCase);

        var activeCultist = Assert.Single(response.ActiveCrafts, c => c.RecipeId == cultistRecipeId);
        Assert.Equal((int)HideoutAreas.CircleOfCultists, activeCultist.AreaType);
        Assert.Equal("Cultist Circle", activeCultist.AreaName);
        Assert.Equal(ScavLootTpl, activeCultist.EndProductTpl);
        Assert.Equal("Bottle of Fierce Hatchling moonshine", activeCultist.ProductLabel);
        Assert.Equal(3, activeCultist.Count);
        Assert.Equal((nowUnix - 22000) + 21600, activeCultist.CompleteTimeUnix);
        Assert.True(activeCultist.IsReadyToCollect);
        Assert.False(activeCultist.IsContinuous);
        Assert.True(activeCultist.IsCultistCircle);
    }

    [Fact]
    public void NonFirOnlyHideoutAndUpgradeEdgeCasesAndAvailableForFinishCraftsWorkEndToEnd()
    {
        var hideout = CreateHideoutTable();

        // Area 1: Generator Lv0 -> Lv1 with non-FIR currency + omitted isSpawnedInSession -> CanUpgradeNow = true
        hideout.Areas!.Add(CreateArea(
            id: "600000000000000000000020",
            type: HideoutAreas.Generator,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(
                    description: "Generator Lv1",
                    constructionTime: 600d,
                    requirements:
                    [
                        new StageRequirement { Type = "Item", TemplateId = new MongoId(RoublesTpl), Count = 10000, IsSpawnedInSession = false },
                        new StageRequirement { Type = "Item", TemplateId = new MongoId(NonFirItemTpl), Count = 2 },
                    ]),
            }));

        // Area 2: Heating Lv0 -> Lv1 is Constructing with all requirements met -> CanUpgradeNow must be false;
        // CompleteTime = 0 -> CompleteTimeUnix must be null
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000021",
            type: HideoutAreas.Heating,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(
                    description: "Heating Lv1",
                    requirements:
                    [
                        new StageRequirement { Type = "Item", TemplateId = new MongoId(NonFirItemTpl), Count = 1, IsSpawnedInSession = false },
                    ]),
            }));

        // Area 3: Security already at MaxLevel (NextStage == null) -> CanUpgradeNow must be false
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000022",
            type: HideoutAreas.Security,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(description: "Security Lv1"),
            }));

        // Area 4: Workbench Lv0 -> Lv1 has met Item req + unmet Area req -> CanUpgradeNow must be false
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000023",
            type: HideoutAreas.Workbench,
            stages: new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(
                    description: "Workbench Lv1",
                    requirements:
                    [
                        new StageRequirement { Type = "Area", AreaType = (int)HideoutAreas.Generator, RequiredLevel = 1 },
                        new StageRequirement { Type = "Item", TemplateId = new MongoId(NonFirItemTpl), Count = 1, IsSpawnedInSession = false },
                    ]),
            }));

        const string finishableRecipeId = "700000000000000000000020";
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: finishableRecipeId,
            areaType: HideoutAreas.Workbench,
            endProductTpl: EndProductTpl,
            count: 1,
            productionTime: 1200d));

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "NonFirTester", Side = "Bear", Level = 5 },
            Inventory = new BotBaseInventory
            {
                Items =
                [
                    new Item { Id = new MongoId("800000000000000000000020"), Template = new MongoId(RoublesTpl), Upd = new Upd { StackObjectsCount = 15000, SpawnedInSession = false } },
                    new Item { Id = new MongoId("800000000000000000000021"), Template = new MongoId(NonFirItemTpl), Upd = new Upd { StackObjectsCount = 2, SpawnedInSession = false } },
                ],
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    new BotHideoutArea { Type = HideoutAreas.Generator, Level = 0, Constructing = false, CompleteTime = 0 },
                    new BotHideoutArea { Type = HideoutAreas.Heating, Level = 0, Constructing = true, CompleteTime = 0 },
                    new BotHideoutArea { Type = HideoutAreas.Security, Level = 1, Constructing = false, CompleteTime = 0 },
                    new BotHideoutArea { Type = HideoutAreas.Workbench, Level = 0, Constructing = false, CompleteTime = 0 },
                ],
                Production = new Dictionary<MongoId, Production?>
                {
                    [new MongoId(finishableRecipeId)] = new Production
                    {
                        RecipeId = new MongoId(finishableRecipeId),
                        StartTimestamp = nowUnix - 10,
                        ProductionTime = 1200,
                        InProgress = false,
                        SptIsComplete = false,
                        AvailableForFinish = true,
                        Products = [],
                    },
                },
            },
        };

        var jsonUtil = CreateJsonUtil();
        using var temp = new TempTestDirectory();
        var provider = CreateProvider(temp, hideout, pmc, jsonUtil);
        var response = provider.Build(ProfileId);

        Assert.Equal("non_fir", response.HideoutFirPolicy);

        var generator = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Generator);
        Assert.True(generator.CanUpgradeNow);
        Assert.All(generator.NextStage!.Requirements, static r => Assert.True(r.IsMet));

        var heating = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Heating);
        Assert.True(heating.IsConstructing);
        Assert.Null(heating.CompleteTimeUnix);
        Assert.False(heating.CanUpgradeNow);
        Assert.All(heating.NextStage!.Requirements, static r => Assert.True(r.IsMet));

        var security = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Security);
        Assert.Null(security.NextStage);
        Assert.Empty(security.UpcomingStages);
        Assert.False(security.CanUpgradeNow);

        var workbench = Assert.Single(response.Areas, a => a.Type == (int)HideoutAreas.Workbench);
        Assert.False(workbench.CanUpgradeNow);
        var areaReq = Assert.Single(workbench.NextStage!.Requirements, r => r.Kind == "Area");
        Assert.Equal((int)HideoutAreas.Generator, areaReq.AreaType);
        Assert.False(areaReq.IsMet);

        var activeCraft = Assert.Single(response.ActiveCrafts!);
        Assert.True(activeCraft.IsReadyToCollect);
        Assert.Equal((nowUnix - 10) + 1200, activeCraft.CompleteTimeUnix);
        Assert.False(activeCraft.IsContinuous);
    }

    [Theory]
    [InlineData(true, false, false, false, "all_fir")]
    [InlineData(false, true, false, false, "non_fir")]
    [InlineData(false, true, true, false, "non_fir")]
    [InlineData(true, true, false, false, "mixed")]
    [InlineData(false, false, false, true, "non_fir")]
    public void HideoutFirPolicyExcludesCurrenciesAndChildAreasAndClassifiesCorrectly(
        bool includeFirItem,
        bool includeNonFirItem,
        bool omitNonFirFlag,
        bool currencyOnly,
        string expectedPolicy)
    {
        var hideout = CreateHideoutTable();
        var requirements = new List<StageRequirement>();
        if (currencyOnly || includeFirItem || includeNonFirItem)
        {
            requirements.Add(new StageRequirement
            {
                Type = "Item",
                TemplateId = new MongoId(DollarsTpl),
                Count = 1000,
                IsSpawnedInSession = true,
            });
        }

        if (includeFirItem)
        {
            requirements.Add(new StageRequirement
            {
                Type = "Item",
                TemplateId = new MongoId(FirItemTpl),
                Count = 1,
                IsSpawnedInSession = true,
            });
        }

        if (includeNonFirItem)
        {
            requirements.Add(new StageRequirement
            {
                Type = "Item",
                TemplateId = new MongoId(NonFirItemTpl),
                Count = 1,
                IsSpawnedInSession = omitNonFirFlag ? null : false,
            });
        }

        const string rootAreaId = "600000000000000000000010";
        hideout.Areas!.Add(CreateArea(
            id: rootAreaId,
            type: HideoutAreas.Generator,
            stages: new Dictionary<string, Stage>
            {
                ["1"] = CreateStage(requirements: requirements),
            }));
        // Child area with FIR item must be ignored when classifying player-facing HideoutFirPolicy.
        hideout.Areas.Add(CreateArea(
            id: "600000000000000000000011",
            type: HideoutAreas.WeaponStandSecondary,
            stages: new Dictionary<string, Stage>
            {
                ["1"] = CreateStage(
                    requirements:
                    [
                        new StageRequirement
                        {
                            Type = "Item",
                            TemplateId = new MongoId(FirItemTpl),
                            Count = 1,
                            IsSpawnedInSession = true,
                        },
                    ]),
            },
            parentArea: new MongoId(rootAreaId)));

        var jsonUtil = CreateJsonUtil();
        using var temp = new TempTestDirectory();
        var provider = CreateProvider(temp, hideout, new PmcData { Info = new SptInfo { Nickname = "P", Side = "Usec", Level = 1 } }, jsonUtil);
        var response = provider.Build(ProfileId);

        Assert.Equal(expectedPolicy, response.HideoutFirPolicy);
    }

    [Fact]
    public void DtoSerializationPreservesBackwardsCompatibilityWhenOptionalFieldsAreNull()
    {
        var legacy = new HideoutProgressResponseDto(
            "1",
            "ver",
            "2026-01-01T00:00:00Z",
            new TaskStatusProfileDto("p", "P", "Usec", 1),
            [
                new HideoutAreaProgressDto(
                    0,
                    "Vents",
                    0,
                    1,
                    0d,
                    false,
                    string.Empty,
                    new HideoutNextStageDto(1, "Desc", [new HideoutRequirementDto("Item", "Screw", 1, 0, false, false, "tpl")]),
                    []),
            ]);

        var json = JsonSerializer.Serialize(legacy);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("hideoutFirPolicy", out _));
        Assert.False(root.TryGetProperty("craftRecipes", out _));
        Assert.False(root.TryGetProperty("activeCrafts", out _));

        var area = root.GetProperty("areas")[0];
        Assert.False(area.TryGetProperty("completeTimeUnix", out _));
        Assert.False(area.GetProperty("canUpgradeNow").GetBoolean());
        var next = area.GetProperty("nextStage");
        Assert.False(next.TryGetProperty("constructionTimeSeconds", out _));
        Assert.False(next.GetProperty("requirements")[0].TryGetProperty("areaType", out _));
    }

    private static ProfileHideoutProgressSnapshotProvider CreateProvider(
        TempTestDirectory temp,
        HideoutTable hideout,
        PmcData pmc,
        JsonUtil jsonUtil)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var profileResolver = CreateProfileResolver(logger, temp.FilePath("profile.json"), new SptProfile
        {
            ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileId) },
            CharacterData = new Characters { PmcData = pmc },
        });

        var globalDict = new GlobalLocaleDictionary
        {
            ["hideout_area_5_name"] = "Heating",
            ["hideout_area_10_name"] = "Workbench",
            ["hideout_area_14_name"] = "Scav Case",
            ["hideout_area_27_name"] = "Cultist Circle",
            [$"{EndProductTpl} Name"] = "Physical Bitcoin",
            [$"{ScavLootTpl} Name"] = "Bottle of Fierce Hatchling moonshine",
            [$"{NonFirItemTpl} Name"] = "Screw nuts",
            [$"{FirItemTpl} Name"] = "Corrugated hose",
            [$"{ToolTpl} Name"] = "Leatherman Multitool",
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
            new HideoutProductionCatalogFileService(hideout, jsonUtil));
    }

    private static HideoutArea CreateArea(
        string id,
        HideoutAreas type,
        Dictionary<string, Stage> stages,
        MongoId? parentArea = null)
        => new()
        {
            Id = new MongoId(id),
            Type = type,
            Requirements = [],
            CraftGivesExperience = false,
            DisplayLevel = true,
            EnableAreaRequirements = false,
            IsEnabled = true,
            IsTakeFromSlotLocked = false,
            NeedsFuel = false,
            ParentArea = parentArea,
            Stages = stages,
        };

    private static Stage CreateStage(
        string? description = null,
        double constructionTime = 0d,
        List<StageRequirement>? requirements = null)
        => new()
        {
            Description = description ?? string.Empty,
            Requirements = requirements ?? [],
            AutoUpgrade = false,
            Bonuses = [],
            ConstructionTime = constructionTime,
            Container = default,
            DisplayInterface = true,
            Improvements = [],
            Slots = 0,
        };

    [Fact]
    public void GeneratorStatusExtractsPowerFuelSlotsPercentAndSolarBurnReduction()
    {
        const string blueFuelTpl = "5d1b371186f774253763a656";
        const string metalFuelTpl = "5d1b36a186f7742523398433";

        var hideout = CreateHideoutTable();
        hideout.Areas!.Add(CreateArea(
            "600000000000000000000041",
            HideoutAreas.Generator,
            new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(),
                ["2"] = CreateStage(),
            }));
        hideout.Areas.Add(CreateArea(
            "600000000000000000000042",
            HideoutAreas.SolarPower,
            new Dictionary<string, Stage>
            {
                ["0"] = CreateStage(),
                ["1"] = CreateStage(),
            }));

        // 1. Without Solar Power: Generator Lv.2 active with 1 blue tank (30/60) + 1 metal tank (50/100) + 2 empty slots
        var generatorArea = new BotHideoutArea
        {
            Type = HideoutAreas.Generator,
            Level = 2,
            Active = true,
            Slots =
            [
                new HideoutSlot
                {
                    LocationIndex = 0,
                    Items = [new HideoutItem { Id = new MongoId("900000000000000000000001"), Template = new MongoId(blueFuelTpl), Upd = new Upd { Resource = new UpdResource { Value = 30 } } }],
                },
                new HideoutSlot
                {
                    LocationIndex = 1,
                    Items = [new HideoutItem { Id = new MongoId("900000000000000000000002"), Template = new MongoId(metalFuelTpl), Upd = new Upd { Resource = new UpdResource { Value = 50 } } }],
                },
                new HideoutSlot { LocationIndex = 2, Items = [] },
                new HideoutSlot { LocationIndex = 3, Items = [] },
            ],
        };

        var pmcNoSolar = new PmcData
        {
            Info = new SptInfo { Nickname = "FuelTester", Side = "Usec", Level = 20 },
            Inventory = new BotBaseInventory { Items = [] },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    generatorArea,
                    new BotHideoutArea { Type = HideoutAreas.SolarPower, Level = 0 },
                ],
                Production = [],
            },
        };

        var jsonUtil = CreateJsonUtil();
        using var tempA = new TempTestDirectory();
        var responseNoSolar = CreateProvider(tempA, hideout, pmcNoSolar, jsonUtil).Build(ProfileId);
        Assert.NotNull(responseNoSolar.Generator);
        Assert.Equal(2, responseNoSolar.Generator!.Level);
        Assert.True(responseNoSolar.Generator.IsActive);
        Assert.Equal(2, responseNoSolar.Generator.FuelSlotsFilled);
        Assert.Equal(4, responseNoSolar.Generator.FuelSlotsTotal);
        Assert.Equal(50, responseNoSolar.Generator.FuelRemainingPercent); // (30+50)/(60+100) = 50%
        Assert.NotNull(responseNoSolar.Generator.FuelRemainingSeconds);
        Assert.True(responseNoSolar.Generator.FuelRemainingSeconds > 0);

        // 2. With Solar Power Lv.1: fuel burn rate halves, doubling remaining fuel seconds
        var pmcWithSolar = new PmcData
        {
            Info = pmcNoSolar.Info,
            Inventory = pmcNoSolar.Inventory,
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas =
                [
                    generatorArea,
                    new BotHideoutArea { Type = HideoutAreas.SolarPower, Level = 1 },
                ],
                Production = [],
            },
        };

        using var tempB = new TempTestDirectory();
        var responseWithSolar = CreateProvider(tempB, hideout, pmcWithSolar, jsonUtil).Build(ProfileId);
        Assert.NotNull(responseWithSolar.Generator?.FuelRemainingSeconds);
        Assert.InRange(
            responseWithSolar.Generator!.FuelRemainingSeconds!.Value,
            (responseNoSolar.Generator.FuelRemainingSeconds!.Value * 2) - 5,
            (responseNoSolar.Generator.FuelRemainingSeconds!.Value * 2) + 5);
    }

    private static HideoutProduction CreateRecipe(
        string id,
        HideoutAreas areaType,
        string endProductTpl,
        int count = 1,
        double productionTime = 0d,
        bool continuous = false,
        bool locked = false,
        List<Requirement>? requirements = null)
        => new()
        {
            Id = new MongoId(id),
            AreaType = areaType,
            EndProduct = new MongoId(endProductTpl),
            Count = count,
            ProductionTime = productionTime,
            Continuous = continuous,
            Locked = locked,
            IsCodeProduction = false,
            IsEncoded = false,
            NeedFuelForAllProductionTime = false,
            ProductionLimitCount = 0,
            Requirements = requirements ?? [],
        };

    private sealed class TestItemTemplate
    {
        public string? Template { get; init; }

        public TestUpd? Upd { get; init; }
    }

    private sealed class TestItemUnderscoreTpl
    {
        public string? _tpl { get; init; }

        public TestUpd? Upd { get; init; }
    }

    private sealed class TestItemPascalTpl
    {
        public string? Tpl { get; init; }

        public TestUpd? Upd { get; init; }
    }

    private sealed class TestItemLowerTpl
    {
        public string? tpl { get; init; }

        public TestUpd? Upd { get; init; }
    }

    private sealed class TestUpd
    {
        public long StackObjectsCount { get; init; }

        public bool SpawnedInSession { get; init; }
    }
}
