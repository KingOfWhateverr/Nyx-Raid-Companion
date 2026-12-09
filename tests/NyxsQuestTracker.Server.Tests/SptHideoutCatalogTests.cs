using System.Text.Json;
using NyxsQuestTracker.Server.Hideout;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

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
        var playerFacing = ProfileHideoutProgressSnapshotProvider.SelectPlayerFacingAreas(definitions);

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
        var second = catalog.LoadAreas(out var secondVersion);
        hideout.Areas!.Add(CreateArea(HideoutAreas.Library));
        var third = catalog.LoadAreas(out var thirdVersion);
        var unchanged = catalog.LoadAreas(out var unchangedVersion);

        var firstArea = Assert.Single(first);
        Assert.Equal((int)HideoutAreas.Workbench, firstArea.Type);
        Assert.Equal(1, ReadInt(Assert.Single(firstArea.Stages[1].Requirements).Payload, "requiredLevel"));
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

        var questRequirement = new Requirement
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
                questRequirement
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
            ProductionTime = 0d
        });
        hideout.Production!.CultistRecipes!.Add(new CultistRecipe
        {
            Id = new MongoId("555555555555555555555555")
        });

        var first = catalog.LoadRecipes(out var firstVersion);
        questRequirement.QuestId = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb");
        var second = catalog.LoadRecipes(out var secondVersion);
        var unchanged = catalog.LoadRecipes(out var unchangedVersion);

        Assert.Equal(3, first.Count);
        var ordinary = Assert.Single(first, recipe => recipe.Section.Equals("recipes", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((int)HideoutAreas.Workbench, ordinary.AreaType);
        Assert.Equal(3, ordinary.RequiredAreaLevel);
        Assert.Equal("222222222222222222222222", ordinary.EndProductTpl);
        Assert.Equal(2, ordinary.Count);
        Assert.True(ordinary.IsLocked);
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaa", Assert.Single(ordinary.QuestIds));
        Assert.Single(first, recipe => recipe.Section.Equals("scavRecipes", StringComparison.OrdinalIgnoreCase));
        Assert.Single(first, recipe => recipe.Section.Equals("cultistRecipes", StringComparison.OrdinalIgnoreCase));

        var changedOrdinary = Assert.Single(second, recipe => recipe.Section.Equals("recipes", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("bbbbbbbbbbbbbbbbbbbbbbbb", Assert.Single(changedOrdinary.QuestIds));
        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Same(second, unchanged);
        Assert.Equal(secondVersion, unchangedVersion);
    }

    [Fact]
    public void StageConstructionTimeAndProductionTimeAndContinuousAreParsed()
    {
        var hideout = CreateHideoutTable();
        var area = CreateArea(HideoutAreas.Heating);
        area.Stages!["0"].ConstructionTime = 0d;
        area.Stages["1"].ConstructionTime = 7200.6d;
        area.Stages["2"] = CreateStage(constructionTime: -10d);
        hideout.Areas!.Add(area);

        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "111111111111111111111111",
            areaType: HideoutAreas.Workbench,
            endProductTpl: "222222222222222222222222",
            productionTime: 3600.4d,
            continuous: false));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: "111111111111111111111112",
            areaType: HideoutAreas.BitcoinFarm,
            endProductTpl: "59faff1d86f7746c51718c9c",
            productionTime: 0d,
            continuous: true));
        hideout.Production.Recipes.Add(CreateRecipe(
            id: "111111111111111111111113",
            areaType: HideoutAreas.WaterCloset,
            endProductTpl: "222222222222222222222223",
            productionTime: -5d));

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

    private static Stage CreateStage(double constructionTime = 0d, params StageRequirement[] requirements)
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
        double productionTime = 0d,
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
