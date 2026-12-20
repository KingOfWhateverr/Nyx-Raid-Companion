using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Common.Models.Logging;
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
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RequiredItemsInventoryTests
{
    [Fact]
    public void InventoryCounterPreservesStacksAndQualifiersForRelevantTemplatesOnly()
    {
        var inventory = new object[]
        {
            Item("wanted", 4, foundInRaid: true, dogtagLevel: 25, durability: 40, maxDurability: 80, isEncoded: true),
            Item("wanted", 2, foundInRaid: false, dogtagLevel: 25, durability: 40, maxDurability: 80, isEncoded: true),
            Item("other", 99, foundInRaid: true),
            new TestInventoryItem { Tpl = "single" },
        };
        var relevant = new HashSet<string>(["wanted", "single"], StringComparer.OrdinalIgnoreCase);

        var stacks = new ProfileInventoryCounter().CountRelevantItems(inventory, relevant);

        Assert.Equal(3, stacks.Count);
        var wanted = stacks.Where(static stack => stack.TemplateId == "wanted").ToArray();
        Assert.Equal(6, wanted.Sum(static stack => stack.Count));
        Assert.Equal(4, wanted.Where(static stack => stack.FoundInRaid).Sum(static stack => stack.Count));
        Assert.All(wanted, static stack =>
        {
            Assert.Equal(25, stack.DogtagLevel);
            Assert.Equal(50d, stack.DurabilityPercent);
            Assert.True(stack.IsEncoded);
        });
        var single = Assert.Single(stacks, static stack => stack.TemplateId == "single");
        Assert.Equal(1, single.Count);
        Assert.False(single.FoundInRaid);
        Assert.Null(single.DogtagLevel);
        Assert.Null(single.DurabilityPercent);
        Assert.Null(single.IsEncoded);
        Assert.DoesNotContain(stacks, static stack => stack.TemplateId == "other");
    }

    [Fact]
    public void RelevantTemplateExtractionTraversesChildrenAndExcludesTaskItems()
    {
        var nested = Objective(
            "nested",
            [Requirement("tracked", isTaskItem: false), Requirement("task-item", isTaskItem: true)]);
        var root = Objective("root", null, [nested]);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ProfileRequiredItemInventorySnapshotProvider.AddRelevantTemplateIds([root], result);

        Assert.Equal(["tracked"], result.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void RelevantTemplateExtractionIncludesPlayerFacingHideoutItems()
    {
        using var document = JsonDocument.Parse("""{"templateId":"hideout-item"}""");
        var definitions = new[]
        {
            new HideoutAreaDefinition(1, 1, new Dictionary<int, HideoutStageDefinition>
            {
                [1] = new(1, [new HideoutRequirementRaw("Item", document.RootElement.Clone())])
            }),
            new HideoutAreaDefinition(2, 1, new Dictionary<int, HideoutStageDefinition>
            {
                [1] = new(1, [new HideoutRequirementRaw("Item", document.RootElement.Clone())])
            }, ParentAreaId: "parent")
        };
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ProfileRequiredItemInventorySnapshotProvider.AddHideoutTemplateIds(definitions, result);

        Assert.Equal(["hideout-item"], result);
    }

    [Fact]
    public void RelevantTemplateExtractionIncludesHideoutProductionEndProductAndIngredientsAndSkipsLockedRecipes()
    {
        using var itemDoc = JsonDocument.Parse("""{"templateId":"craft-ing"}""");
        using var toolDoc = JsonDocument.Parse("""{"templateId":"craft-tool"}""");
        using var lockedDoc = JsonDocument.Parse("""{"templateId":"locked-ing"}""");
        using var areaDoc = JsonDocument.Parse("""{"areaType":10,"requiredLevel":1}""");

        var recipes = new[]
        {
            new HideoutProductionRecipeDefinition(
                "recipes",
                "r1",
                10,
                1,
                "craft-product",
                1,
                IsLocked: false,
                [],
                [
                    new HideoutProductionRequirementDefinition("Area", null, 10, 1, areaDoc.RootElement.Clone()),
                    new HideoutProductionRequirementDefinition("Item", null, null, null, itemDoc.RootElement.Clone()),
                    new HideoutProductionRequirementDefinition("Tool", null, null, null, toolDoc.RootElement.Clone()),
                ]),
            new HideoutProductionRecipeDefinition(
                "recipes",
                "r2",
                10,
                1,
                "locked-product",
                1,
                IsLocked: true,
                [],
                [
                    new HideoutProductionRequirementDefinition("Item", null, null, null, lockedDoc.RootElement.Clone()),
                ]),
        };

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ProfileRequiredItemInventorySnapshotProvider.AddHideoutProductionTemplateIds(recipes, result);

        Assert.Equal(
            ["craft-ing", "craft-product", "craft-tool"],
            result.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void ItemsVersionIsStableAcrossInputOrderingAndChangesWithCounts()
    {
        var profile = new TaskStatusProfileDto("profile", "PMC", "Usec", 42);
        var firstStacks = new List<RequiredItemInventoryStackDto>
        {
            new("b", 2, true, DogtagLevel: 25),
            new("a", 3, false, DurabilityPercent: 50),
        };
        var reversedStacks = new List<RequiredItemInventoryStackDto>
        {
            new("a", 3, false, DurabilityPercent: 50),
            new("b", 2, true, DogtagLevel: 25),
        };

        var first = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["b", "a"],
            firstStacks);
        var reordered = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["a", "b"],
            reversedStacks);
        reversedStacks[1] = new("b", 3, true, DogtagLevel: 25);
        var changed = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["a", "b"],
            reversedStacks);

        Assert.Equal(first, reordered);
        Assert.NotEqual(first, changed);
    }

    [Fact]
    public void ItemsVersionInvalidatesWhenLoadoutOrTaskPouchChangesAndIsOrderIndependent()
    {
        var profile = new TaskStatusProfileDto("profile", "PMC", "Usec", 42);
        var stacks = new RequiredItemInventoryStackDto[] { new("owned", 1, false) };

        var loadoutA = new PmcLoadoutSnapshotDto(
            EquippedWeapons:
            [
                new EquippedWeaponSnapshotDto(
                    "FirstPrimaryWeapon",
                    "wpn-1",
                    "AK-74N",
                    [new LoadoutItemRefDto("mod-b", "Mod B"), new LoadoutItemRefDto("mod-a", "Mod A")]),
                new EquippedWeaponSnapshotDto(
                    "Holster",
                    "wpn-2",
                    "PM",
                    []),
            ],
            EquippedGear:
            [
                new LoadoutItemRefDto("helm-1", "Helmet", "Headwear"),
                new LoadoutItemRefDto("nvg-1", "NVG", "mod_nvg"),
            ],
            CarriedItems:
            [
                new CarriedLoadoutItemDto("med-1", "Salewa", 2, 1, 1),
                new CarriedLoadoutItemDto("ammo-1", "5.45 BT", 30, 0, 30),
            ],
            TaskRaidItems:
            [
                new TaskInventoryItemDto("qr-1", "q-tpl-1", "Pocket Watch"),
            ],
            TaskStashItems:
            [
                new TaskInventoryItemDto("qs-1", "q-tpl-2", "Secure Folder"),
            ]);

        var loadoutReordered = new PmcLoadoutSnapshotDto(
            EquippedWeapons: [loadoutA.EquippedWeapons[1], loadoutA.EquippedWeapons[0] with { AttachedMods = [loadoutA.EquippedWeapons[0].AttachedMods[1], loadoutA.EquippedWeapons[0].AttachedMods[0]] }],
            EquippedGear: [loadoutA.EquippedGear[1], loadoutA.EquippedGear[0]],
            CarriedItems: [loadoutA.CarriedItems[1], loadoutA.CarriedItems[0]],
            TaskRaidItems: loadoutA.TaskRaidItems,
            TaskStashItems: loadoutA.TaskStashItems);

        var versionA = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, loadoutA);
        var versionReordered = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, loadoutReordered);
        Assert.Equal(versionA, versionReordered);

        var weaponChanged = loadoutA with
        {
            EquippedWeapons =
            [
                loadoutA.EquippedWeapons[0] with { TemplateId = "wpn-3", Label = "M4A1" },
                loadoutA.EquippedWeapons[1],
            ],
        };
        var weaponModChanged = loadoutA with
        {
            EquippedWeapons =
            [
                loadoutA.EquippedWeapons[0] with { AttachedMods = [new LoadoutItemRefDto("mod-a", "Mod A")] },
                loadoutA.EquippedWeapons[1],
            ],
        };
        var gearChanged = loadoutA with { EquippedGear = [new LoadoutItemRefDto("helm-1", "Helmet", "Headwear")] };
        var carriedChanged = loadoutA with { CarriedItems = [new CarriedLoadoutItemDto("med-1", "Salewa", 2, 2, 1), loadoutA.CarriedItems[1]] };
        var carriedSecuredChanged = loadoutA with { CarriedItems = [new CarriedLoadoutItemDto("med-1", "Salewa", 2, 1, 2), loadoutA.CarriedItems[1]] };
        var taskRaidChanged = loadoutA with { TaskRaidItems = [] };
        var taskStashChanged = loadoutA with { TaskStashItems = [] };

        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponModChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, gearChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedSecuredChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, taskRaidChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, taskStashChanged));
    }

    [Fact]
    public void FullAndUnchangedSnapshotsShareVersionIdentityButOnlyFullCarriesCounts()
    {
        var profile = new TaskStatusProfileDto("profile", "PMC", "Usec", 42);
        var version = new RequiredItemInventoryVersionResponseDto(
            "1",
            "index",
            "items-version",
            DateTimeOffset.UnixEpoch.ToString("O"),
            profile,
            2);
        var prepared = new ProfileRequiredItemInventorySnapshotProvider.PreparedRequiredItemInventorySnapshot(
            version,
            new RequiredItemInventoryStackDto[]
            {
                new("owned", 3, true, DogtagLevel: 50, DurabilityPercent: 75, IsEncoded: true),
            });

        var full = ProfileRequiredItemInventorySnapshotProvider.Build(prepared);
        var unchanged = ProfileRequiredItemInventorySnapshotProvider.BuildUnchanged(version);

        var count = Assert.Single(full.Items);
        Assert.Equal("owned", count.TemplateId);
        Assert.Equal(3, count.Count);
        Assert.True(count.FoundInRaid);
        Assert.Equal(50, count.DogtagLevel);
        Assert.Equal(75d, count.DurabilityPercent);
        Assert.True(count.IsEncoded);
        Assert.Equal(version.ItemsVersion, full.ItemsVersion);
        Assert.Equal(version.ItemsVersion, unchanged.ItemsVersion);
        Assert.True(unchanged.Unchanged);
        Assert.Equal(version.TrackedTemplateCount, unchanged.TrackedTemplateCount);
    }

    [Fact]
    public void InventoryCounterCalculatesRepairedDurabilityAgainstTemplateMaxWithFallback()
    {
        const string zabraloTpl = "545cdb794bdc2d3a198b456a";
        const string fallbackOnlyTpl = "545cdb794bdc2d3a198b456b";
        const string uncatalogedTpl = "545cdb794bdc2d3a198b456c";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(zabraloTpl)] = new TemplateItem
        {
            Id = new MongoId(zabraloTpl),
            Properties = new TemplateItemProperties { MaxDurability = 85d, Durability = 85d },
        };
        templates.Items[new MongoId(fallbackOnlyTpl)] = new TemplateItem
        {
            Id = new MongoId(fallbackOnlyTpl),
            Properties = new TemplateItemProperties { MaxDurability = null, Durability = 50d },
        };

        var itemCatalog = new SptItemTemplateCatalog(templates);
        var counter = new ProfileInventoryCounter(itemCatalog);

        var inventory = new object[]
        {
            // Repaired 35/35 Zabralo with template MaxDurability=85 -> ~41.18%, NOT 100%
            Item(zabraloTpl, 1, foundInRaid: false, durability: 35d, maxDurability: 35d),
            // Template using Durability fallback (50) with current durability 25 -> 50%
            Item(fallbackOnlyTpl, 1, foundInRaid: false, durability: 25d, maxDurability: 25d),
            // Template missing from catalog falls back to upd.Repairable.MaxDurability (40/80 -> 50%)
            Item(uncatalogedTpl, 1, foundInRaid: true, durability: 40d, maxDurability: 80d),
        };
        var relevant = new HashSet<string>([zabraloTpl, fallbackOnlyTpl, uncatalogedTpl], StringComparer.OrdinalIgnoreCase);

        var stacks = counter.CountRelevantItems(inventory, relevant);

        var zabraloStack = Assert.Single(stacks, s => s.TemplateId == zabraloTpl);
        Assert.NotNull(zabraloStack.DurabilityPercent);
        Assert.Equal(41.18d, zabraloStack.DurabilityPercent!.Value, precision: 2);

        var fallbackStack = Assert.Single(stacks, s => s.TemplateId == fallbackOnlyTpl);
        Assert.Equal(50d, fallbackStack.DurabilityPercent);

        var uncatalogedStack = Assert.Single(stacks, s => s.TemplateId == uncatalogedTpl);
        Assert.Equal(50d, uncatalogedStack.DurabilityPercent);
        Assert.True(uncatalogedStack.FoundInRaid);
    }

    [Fact]
    public void SnapshotProviderTracksCraftIngredientsAndEndProductWithFirSplitAndCachesStaticTpls()
    {
        const string profileWithRepId = "111111111111111111111101";
        const string profilePlainId = "111111111111111111111102";
        const string taskTpl = "590c2e1186f77425357b6101";
        const string craftProductTpl = "590c2e1186f77425357b6102";
        const string craftIngredientTpl = "590c2e1186f77425357b6103";
        const string craftToolTpl = "590c2e1186f77425357b6104";
        const string lockedCraftIngTpl = "590c2e1186f77425357b6105";
        const string repeatableTpl = "590c2e1186f77425357b6106";
        const string armorTpl = "545cdb794bdc2d3a198b456a";

        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nrc-items-craft-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: "1.1.0",
                IndexVersion: $"idx-craft-{Guid.NewGuid():N}",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new TaskTreeIndexStatsDto(2, 1, 1, 0),
                Traders:
                [
                    new TaskTreeTraderDto(
                        "54cb50c76803fa8b248b4571",
                        "Prapor",
                        [
                            new TaskBranchDto(
                                TaskId: "q-craft-check",
                                TaskName: "q-craft-check",
                                Title: "Craft Check",
                                TraderId: "54cb50c76803fa8b248b4571",
                                MinLevel: 1,
                                RequiredSide: "any",
                                PrerequisiteTaskIds: [],
                                StartRequirements: [],
                                Rewards: [],
                                StartingItems: [],
                                FailRewards: [],
                                CompletionState: "Success",
                                AcceptDelaySecondsMin: null,
                                AcceptDelaySecondsMax: null,
                                LeadsTo: [],
                                UnlockedBy: [],
                                LinkedOtherTraderTasks: [],
                                Objectives: [Objective("obj-1", [Requirement(taskTpl, isTaskItem: false), Requirement(armorTpl, isTaskItem: false)])],
                                FailConditions: [],
                                FailRules: []),
                        ]),
                ]);

            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData
                {
                    Recipes =
                    [
                        new HideoutProduction
                        {
                            Id = new MongoId("700000000000000000000001"),
                            AreaType = HideoutAreas.Workbench,
                            EndProduct = new MongoId(craftProductTpl),
                            Count = 1,
                            ProductionTime = 0d,
                            IsEncoded = false,
                            Locked = false,
                            NeedFuelForAllProductionTime = false,
                            Continuous = false,
                            ProductionLimitCount = 0,
                            IsCodeProduction = false,
                            Requirements =
                            [
                                new Requirement { Type = "Item", TemplateId = new MongoId(craftIngredientTpl), Count = 2, IsSpawnedInSession = true },
                                new Requirement { Type = "Tool", TemplateId = new MongoId(craftToolTpl) },
                            ],
                        },
                        new HideoutProduction
                        {
                            Id = new MongoId("700000000000000000000002"),
                            AreaType = HideoutAreas.Workbench,
                            EndProduct = new MongoId(lockedCraftIngTpl),
                            Count = 1,
                            ProductionTime = 0d,
                            IsEncoded = false,
                            Locked = true,
                            NeedFuelForAllProductionTime = false,
                            Continuous = false,
                            ProductionLimitCount = 0,
                            IsCodeProduction = false,
                            Requirements =
                            [
                                new Requirement { Type = "Item", TemplateId = new MongoId(lockedCraftIngTpl), Count = 1 },
                            ],
                        },
                    ],
                    ScavRecipes = [],
                    CultistRecipes = [],
                },
                Settings = null!,
                Qte = [],
            };

            var templates = CreateEmptyTemplateTable();
            templates.Items[new MongoId(armorTpl)] = new TemplateItem
            {
                Id = new MongoId(armorTpl),
                Properties = new TemplateItemProperties { MaxDurability = 85d },
            };
            var itemCatalog = new SptItemTemplateCatalog(templates);

            var pmcWithRepeatable = new PmcData
            {
                Info = new SptInfo { Nickname = "RepUser", Side = "Usec", Level = 10 },
                Inventory = new BotBaseInventory
                {
                    Items =
                    [
                        new SptItem { Id = new MongoId("800000000000000000000001"), Template = new MongoId(craftIngredientTpl), Upd = new Upd { StackObjectsCount = 2, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId("800000000000000000000002"), Template = new MongoId(craftIngredientTpl), Upd = new Upd { StackObjectsCount = 3, SpawnedInSession = false } },
                        new SptItem { Id = new MongoId("800000000000000000000003"), Template = new MongoId(craftProductTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false } },
                        new SptItem { Id = new MongoId("800000000000000000000004"), Template = new MongoId(craftToolTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = false } },
                        new SptItem { Id = new MongoId("800000000000000000000005"), Template = new MongoId(repeatableTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId("800000000000000000000006"), Template = new MongoId(lockedCraftIngTpl), Upd = new Upd { StackObjectsCount = 5, SpawnedInSession = true } },
                        new SptItem
                        {
                            Id = new MongoId("800000000000000000000007"),
                            Template = new MongoId(armorTpl),
                            Upd = new Upd
                            {
                                StackObjectsCount = 1,
                                Repairable = new UpdRepairable { Durability = 35d, MaxDurability = 35d },
                            },
                        },
                    ],
                },
                RepeatableQuests =
                [
                    new PmcDataRepeatableQuest
                    {
                        Name = "Daily",
                        ChangeRequirement = [],
                        InactiveQuests = [],
                        ActiveQuests =
                        [
                            new RepeatableQuest
                            {
                                Id = new MongoId("710000000000000000000001"),
                                CanShowNotificationsInGame = false,
                                TraderId = new MongoId("54cb50c76803fa8b248b4571"),
                                Location = "any",
                                Name = "Daily",
                                Description = string.Empty,
                                FailMessageText = string.Empty,
                                Note = string.Empty,
                                Image = string.Empty,
                                Side = "Pmc",
                                IsKey = false,
                                Restartable = true,
                                InstantComplete = false,
                                SecretQuest = false,
                                StartedMessageText = string.Empty,
                                SuccessMessageText = string.Empty,
                                DeclinePlayerMessage = string.Empty,
                                CompletePlayerMessage = string.Empty,
                                Status = default,
                                ChangeQuestMessageText = string.Empty,
                                ProgressSource = "eft",
                                RankingModes = [],
                                GameModes = [],
                                ArenaLocations = [],
                                Type = QuestTypeEnum.Completion,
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
                                            Id = new MongoId("720000000000000000000001"),
                                            DynamicLocale = false,
                                            ConditionType = "HandoverItem",
                                            Target = new ListOrT<string>([repeatableTpl], null!),
                                            Value = 1d,
                                        },
                                    ],
                                },
                            },
                        ],
                    },
                ],
            };

            var pmcPlain = new PmcData
            {
                Info = new SptInfo { Nickname = "PlainUser", Side = "Bear", Level = 10 },
                Inventory = new BotBaseInventory
                {
                    Items =
                    [
                        new SptItem { Id = new MongoId("800000000000000000000010"), Template = new MongoId(repeatableTpl), Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                    ],
                },
            };

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var taskIndexProvider = CreateTaskIndexProvider(tree, tempDir, jsonUtil, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileWithRepId) }, CharacterData = new Characters { PmcData = pmcWithRepeatable } },
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profilePlainId) }, CharacterData = new Characters { PmcData = pmcPlain } });
            var hideoutCatalog = new HideoutCatalogFileService(hideout, jsonUtil);
            var productionCatalog = new HideoutProductionCatalogFileService(hideout, jsonUtil);
            var snapshotCache = new RaidBoardSnapshotCache();

            // Simulate Scoped provider instances across requests.
            var firstProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                taskIndexProvider,
                new ProfileInventoryCounter(),
                hideoutCatalog,
                snapshotCache,
                itemCatalog,
                jsonUtil,
                productionCatalog: productionCatalog);

            var repResponse = firstProvider.Build(profileWithRepId);
            Assert.Equal(6, repResponse.TrackedTemplateCount);

            var ingFir = Assert.Single(repResponse.Items, s => s.TemplateId == craftIngredientTpl && s.FoundInRaid);
            Assert.Equal(2, ingFir.Count);
            var ingNonFir = Assert.Single(repResponse.Items, s => s.TemplateId == craftIngredientTpl && !s.FoundInRaid);
            Assert.Equal(3, ingNonFir.Count);
            Assert.Single(repResponse.Items, s => s.TemplateId == craftProductTpl && !s.FoundInRaid && s.Count == 1);
            Assert.Single(repResponse.Items, s => s.TemplateId == craftToolTpl && !s.FoundInRaid && s.Count == 1);
            Assert.Single(repResponse.Items, s => s.TemplateId == repeatableTpl);
            Assert.DoesNotContain(repResponse.Items, s => s.TemplateId == lockedCraftIngTpl);

            var armorStack = Assert.Single(repResponse.Items, s => s.TemplateId == armorTpl);
            Assert.NotNull(armorStack.DurabilityPercent);
            Assert.Equal(41.18d, armorStack.DurabilityPercent!.Value, precision: 2);

            // Second Scoped instance reuses cached static TPLs without leaking profile 1's repeatable TPL.
            var secondProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                taskIndexProvider,
                new ProfileInventoryCounter(itemCatalog),
                hideoutCatalog,
                snapshotCache,
                itemCatalog,
                jsonUtil,
                productionCatalog: productionCatalog);

            var plainResponse = secondProvider.Build(profilePlainId);
            Assert.Equal(5, plainResponse.TrackedTemplateCount);
            Assert.DoesNotContain(plainResponse.Items, s => s.TemplateId == repeatableTpl);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void EquippedCountTracksWornGearWeaponsModsAndPlatesAndExcludesCargoAndStash()
    {
        const string eqRoot = "630000000000000000000001";
        const string stashRoot = "630000000000000000000002";

        const string tplHelmet = "730000000000000000000001";
        const string tplNvgMount = "730000000000000000000002";
        const string tplNvg = "730000000000000000000003";
        const string tplHelmetPlate = "730000000000000000000004";
        const string tplEarpiece = "730000000000000000000005";
        const string tplArmorVest = "730000000000000000000006";
        const string tplArmorPlate = "730000000000000000000007";
        const string tplNestedPlate = "730000000000000000000008";
        const string tplTacticalVest = "730000000000000000000009";
        const string tplRigSoftArmor = "730000000000000000000010";
        const string tplBackpack = "730000000000000000000011";
        const string tplWeapon = "730000000000000000000012";
        const string tplSuppressor = "730000000000000000000013";
        const string tplScope = "730000000000000000000014";
        const string tplPockets = "557ffd194bdc2d28148b457f";
        const string tplSecured = "5857a8bc2459772bad15db29";
        const string tplCargoItem = "730000000000000000000015";

        const string helmetId = "630000000000000000000010";
        const string nvgMountId = "630000000000000000000011";
        const string armorVestId = "630000000000000000000012";
        const string frontPlateId = "630000000000000000000013";
        const string rigId = "630000000000000000000014";
        const string backpackId = "630000000000000000000015";
        const string pocketsId = "630000000000000000000016";
        const string securedId = "630000000000000000000017";
        const string weaponId = "630000000000000000000018";
        const string nestedRigInBackpackId = "630000000000000000000019";

        var pmc = new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Equipment = new MongoId(eqRoot),
                Stash = new MongoId(stashRoot),
                Items =
                [
                    MakeSptItem(eqRoot, "55d7217a4bdc2d86028b456d", null, null),
                    MakeSptItem(stashRoot, "566abbc34bdc2d92178b4576", null, null),

                    // Worn Headwear + mount + NVG + helmet plate
                    MakeSptItem(helmetId, tplHelmet, eqRoot, "Headwear"),
                    MakeSptItem(nvgMountId, tplNvgMount, helmetId, "mod_mount"),
                    MakeSptItem("630000000000000000000020", tplNvg, nvgMountId, "mod_nvg"),
                    MakeSptItem("630000000000000000000021", tplHelmetPlate, helmetId, "Helmet_top"),

                    // Worn Earpiece
                    MakeSptItem("630000000000000000000022", tplEarpiece, eqRoot, "Earpiece"),

                    // Worn ArmorVest + plate + nested plate
                    MakeSptItem(armorVestId, tplArmorVest, eqRoot, "ArmorVest"),
                    MakeSptItem(frontPlateId, tplArmorPlate, armorVestId, "Front_plate"),
                    MakeSptItem("630000000000000000000023", tplNestedPlate, frontPlateId, "Plate_inner"),

                    // Worn TacticalVest + soft armor + cargo items inside grid slots
                    MakeSptItem(rigId, tplTacticalVest, eqRoot, "TacticalVest"),
                    MakeSptItem("630000000000000000000024", tplRigSoftArmor, rigId, "Soft_armor_front"),
                    MakeSptItem("630000000000000000000025", tplCargoItem, rigId, "1"),
                    MakeSptItem("630000000000000000000026", tplSuppressor, rigId, "2"),

                    // Worn Backpack + nested identical backpack + nested rig with its own plate (all cargo -> EquippedCount 0)
                    MakeSptItem(backpackId, tplBackpack, eqRoot, "Backpack"),
                    MakeSptItem("630000000000000000000027", tplBackpack, backpackId, "main"),
                    MakeSptItem("630000000000000000000028", tplArmorPlate, backpackId, "main"),
                    MakeSptItem(nestedRigInBackpackId, tplTacticalVest, backpackId, "main"),
                    MakeSptItem("630000000000000000000029", tplArmorPlate, nestedRigInBackpackId, "Front_plate"),
                    MakeSptItem("630000000000000000000030", tplScope, backpackId, "main"),

                    // Pockets & SecuredContainer (SpecialSlot items and SecuredContainer shell are equipped; regular pocket/pouch cargo is not)
                    MakeSptItem(pocketsId, tplPockets, eqRoot, "Pockets"),
                    MakeSptItem("630000000000000000000031", tplCargoItem, pocketsId, "pocket1"),
                    MakeSptItem("630000000000000000000032", tplScope, pocketsId, "SpecialSlot1"),
                    MakeSptItem(securedId, tplSecured, eqRoot, "SecuredContainer"),
                    MakeSptItem("630000000000000000000033", tplNvg, securedId, "main"),
                    MakeSptItem("630000000000000000000034", tplCargoItem, securedId, "main"),

                    // Worn weapon + mounted suppressor + mounted scope
                    MakeSptItem(weaponId, tplWeapon, eqRoot, "FirstPrimaryWeapon"),
                    MakeSptItem("630000000000000000000035", tplSuppressor, weaponId, "mod_muzzle"),
                    MakeSptItem("630000000000000000000036", tplScope, weaponId, "mod_scope"),

                    // Identical items in Stash (EquippedCount 0)
                    MakeSptItem("630000000000000000000040", tplEarpiece, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000041", tplHelmet, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000042", tplArmorPlate, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000043", tplWeapon, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000044", tplSuppressor, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000045", tplScope, stashRoot, "hideout"),
                    MakeSptItem("630000000000000000000046", tplCargoItem, stashRoot, "hideout"),
                ],
            },
        };

        var relevant = new HashSet<string>(
            [
                tplHelmet,
                tplNvgMount,
                tplNvg,
                tplHelmetPlate,
                tplEarpiece,
                tplArmorVest,
                tplArmorPlate,
                tplNestedPlate,
                tplTacticalVest,
                tplRigSoftArmor,
                tplBackpack,
                tplWeapon,
                tplSuppressor,
                tplScope,
                tplPockets,
                tplSecured,
                tplCargoItem,
            ],
            StringComparer.OrdinalIgnoreCase);

        var (loadout, equippedIds) = new PmcLoadoutSnapshotExtractor().ExtractWithEquippedIds(pmc);
        Assert.Single(loadout.EquippedWeapons);
        var stacks = new ProfileInventoryCounter().CountRelevantItems(pmc.Inventory.Items, relevant, null, equippedIds);

        AssertStackCounts(stacks, tplHelmet, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplNvgMount, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplNvg, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplHelmetPlate, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplEarpiece, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplArmorVest, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplArmorPlate, expectedTotal: 4, expectedEquipped: 1);
        AssertStackCounts(stacks, tplNestedPlate, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplTacticalVest, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplRigSoftArmor, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplBackpack, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplWeapon, expectedTotal: 2, expectedEquipped: 1);
        AssertStackCounts(stacks, tplSuppressor, expectedTotal: 3, expectedEquipped: 1);
        AssertStackCounts(stacks, tplScope, expectedTotal: 4, expectedEquipped: 2);
        AssertStackCounts(stacks, tplPockets, expectedTotal: 1, expectedEquipped: 0);
        AssertStackCounts(stacks, tplSecured, expectedTotal: 1, expectedEquipped: 1);
        AssertStackCounts(stacks, tplCargoItem, expectedTotal: 4, expectedEquipped: 0);

        // Verify JSON serialization omits equippedCount when 0 and emits it when > 0.
        var unequippedStack = Assert.Single(stacks, s => s.TemplateId == tplCargoItem);
        var equippedStack = Assert.Single(stacks, s => s.TemplateId == tplEarpiece);
        Assert.DoesNotContain("equippedCount", JsonSerializer.Serialize(unequippedStack), StringComparison.Ordinal);
        Assert.Contains("\"equippedCount\":1", JsonSerializer.Serialize(equippedStack), StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsVersionChangesWhenMovingTrackedItemBetweenStashAndEquippedSlot()
    {
        const string profileId = "222222222222222222222201";
        const string eqRoot = "640000000000000000000001";
        const string stashRoot = "640000000000000000000002";
        const string armorVestId = "640000000000000000000010";
        const string armorPlateId = "640000000000000000000011";
        const string earpieceId = "640000000000000000000012";

        const string tplArmorVest = "740000000000000000000001";
        const string tplArmorPlate = "740000000000000000000002";
        const string tplEarpiece = "740000000000000000000003";

        // Unit check on ComputeItemsVersion directly
        var profile = new TaskStatusProfileDto(profileId, "Mover", "Usec", 20);
        var unequippedVersion = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx",
            [tplArmorPlate],
            [new RequiredItemInventoryStackDto(tplArmorPlate, 1, false, EquippedCount: 0)]);
        var equippedVersion = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx",
            [tplArmorPlate],
            [new RequiredItemInventoryStackDto(tplArmorPlate, 1, false, EquippedCount: 1)]);
        Assert.NotEqual(unequippedVersion, equippedVersion);

        // End-to-end provider check: moving an armor plate (excluded from Loadout.EquippedGear)
        // or an earpiece from Stash into an equipped slot invalidates ItemsVersion.
        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nrc-equipped-version-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: "1.1.0",
                IndexVersion: $"idx-eq-{Guid.NewGuid():N}",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new TaskTreeIndexStatsDto(1, 1, 1, 0),
                Traders:
                [
                    new TaskTreeTraderDto(
                        "54cb50c76803fa8b248b4571",
                        "Prapor",
                        [
                            new TaskBranchDto(
                                TaskId: "q-eq-check",
                                TaskName: "q-eq-check",
                                Title: "Equipped Check",
                                TraderId: "54cb50c76803fa8b248b4571",
                                MinLevel: 1,
                                RequiredSide: "any",
                                PrerequisiteTaskIds: [],
                                StartRequirements: [],
                                Rewards: [],
                                StartingItems: [],
                                FailRewards: [],
                                CompletionState: "Success",
                                AcceptDelaySecondsMin: null,
                                AcceptDelaySecondsMax: null,
                                LeadsTo: [],
                                UnlockedBy: [],
                                LinkedOtherTraderTasks: [],
                                Objectives:
                                [
                                    Objective(
                                        "obj-eq",
                                        [
                                            Requirement(tplArmorPlate, isTaskItem: false),
                                            Requirement(tplEarpiece, isTaskItem: false),
                                        ]),
                                ],
                                FailConditions: [],
                                FailRules: []),
                        ]),
                ]);

            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
                Settings = null!,
                Qte = [],
            };

            var plateItem = MakeSptItem(armorPlateId, tplArmorPlate, stashRoot, "hideout");
            var earpieceItem = MakeSptItem(earpieceId, tplEarpiece, stashRoot, "hideout");
            var pmc = new PmcData
            {
                Info = new SptInfo { Nickname = "Mover", Side = "Usec", Level = 20 },
                Inventory = new BotBaseInventory
                {
                    Equipment = new MongoId(eqRoot),
                    Stash = new MongoId(stashRoot),
                    Items =
                    [
                        MakeSptItem(eqRoot, "55d7217a4bdc2d86028b456d", null, null),
                        MakeSptItem(stashRoot, "566abbc34bdc2d92178b4576", null, null),
                        MakeSptItem(armorVestId, tplArmorVest, eqRoot, "ArmorVest"),
                        plateItem,
                        earpieceItem,
                    ],
                },
            };

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var taskIndexProvider = CreateTaskIndexProvider(tree, tempDir, jsonUtil, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                new SptProfile
                {
                    ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
                    CharacterData = new Characters { PmcData = pmc },
                });
            var snapshotCache = new RaidBoardSnapshotCache();
            var provider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                taskIndexProvider,
                new ProfileInventoryCounter(),
                new HideoutCatalogFileService(hideout, jsonUtil),
                snapshotCache,
                jsonUtil: jsonUtil);

            var initial = provider.Build(profileId);
            Assert.Equal(0, Assert.Single(initial.Items, s => s.TemplateId == tplArmorPlate).EquippedCount);
            Assert.Equal(0, Assert.Single(initial.Items, s => s.TemplateId == tplEarpiece).EquippedCount);

            // Move armor plate from Stash into ArmorVest Front_plate slot
            plateItem.ParentId = armorVestId;
            plateItem.SlotId = "Front_plate";
            snapshotCache.Clear();

            var afterPlateEquipped = provider.Build(profileId);
            Assert.Equal(1, Assert.Single(afterPlateEquipped.Items, s => s.TemplateId == tplArmorPlate).EquippedCount);
            Assert.Equal(0, Assert.Single(afterPlateEquipped.Items, s => s.TemplateId == tplEarpiece).EquippedCount);
            Assert.NotEqual(initial.ItemsVersion, afterPlateEquipped.ItemsVersion);

            // Move earpiece from Stash into Equipment Earpiece slot
            earpieceItem.ParentId = eqRoot;
            earpieceItem.SlotId = "Earpiece";
            snapshotCache.Clear();

            var afterEarpieceEquipped = provider.Build(profileId);
            Assert.Equal(1, Assert.Single(afterEarpieceEquipped.Items, s => s.TemplateId == tplArmorPlate).EquippedCount);
            Assert.Equal(1, Assert.Single(afterEarpieceEquipped.Items, s => s.TemplateId == tplEarpiece).EquippedCount);
            Assert.NotEqual(afterPlateEquipped.ItemsVersion, afterEarpieceEquipped.ItemsVersion);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SnapshotProviderTracksUnlockedProductionRecipesPerProfileAndSumsLiveCashBalances()
    {
        const string unlockedProfileId = "333333333333333333333301";
        const string lockedProfileId = "333333333333333333333302";
        const string unlockedRecipeId = "730000000000000000000001";
        const string unlockedProductTpl = "590c2e1186f77425357b6201";
        const string unlockedIngredientTpl = "590c2e1186f77425357b6202";
        const string unlockedToolTpl = "590c2e1186f77425357b6203";
        const string rubTpl = "5449016a4bdc2d6f028b456f";
        const string usdTpl = "5696686a4bdc2da3298b456a";
        const string eurTpl = "569668774bdc2da2298b4568";

        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nrc-items-unlocked-cash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: "1.1.0",
                IndexVersion: $"idx-cash-{Guid.NewGuid():N}",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
                Traders: []);

            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData
                {
                    Recipes =
                    [
                        new HideoutProduction
                        {
                            ProductionTime = default!,
                            IsEncoded = default!,
                            NeedFuelForAllProductionTime = default!,
                            Continuous = default!,
                            ProductionLimitCount = default!,
                            IsCodeProduction = default!,
                            Id = new MongoId(unlockedRecipeId),
                            AreaType = HideoutAreas.Workbench,
                            EndProduct = new MongoId(unlockedProductTpl),
                            Count = 1,
                            Locked = true,
                            Requirements =
                            [
                                new Requirement { Type = "Item", TemplateId = new MongoId(unlockedIngredientTpl), Count = 2 },
                                new Requirement { Type = "Tool", TemplateId = new MongoId(unlockedToolTpl) },
                            ],
                        },
                    ],
                    ScavRecipes = [],
                    CultistRecipes = [],
                },
                Settings = null!,
                Qte = [],
            };

            var roubleStack1 = MakeSptItem("900000000000000000000001", rubTpl, null, null, stack: 150_000);
            var pmcUnlocked = new PmcData
            {
                Info = new SptInfo { Nickname = "Unlocked", Side = "Usec", Level = 15 },
                UnlockedInfo = new UnlockedInfo
                {
                    UnlockedProductionRecipe = [new MongoId(unlockedRecipeId)],
                },
                Inventory = new BotBaseInventory
                {
                    Items =
                    [
                        MakeSptItem("900000000000000000000002", unlockedIngredientTpl, null, null, stack: 4, fir: true),
                        MakeSptItem("900000000000000000000003", unlockedToolTpl, null, null, stack: 1),
                        roubleStack1,
                        MakeSptItem("900000000000000000000004", rubTpl, null, null, stack: 50_000),
                        MakeSptItem("900000000000000000000005", usdTpl, null, null, stack: 1_200),
                        MakeSptItem("900000000000000000000006", eurTpl, null, null, stack: 350),
                    ],
                },
            };

            var pmcLocked = new PmcData
            {
                Info = new SptInfo { Nickname = "Locked", Side = "Bear", Level = 15 },
                Inventory = new BotBaseInventory
                {
                    Items =
                    [
                        MakeSptItem("900000000000000000000010", unlockedIngredientTpl, null, null, stack: 4, fir: true),
                    ],
                },
            };

            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var taskIndexProvider = CreateTaskIndexProvider(tree, tempDir, jsonUtil, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(unlockedProfileId) }, CharacterData = new Characters { PmcData = pmcUnlocked } },
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(lockedProfileId) }, CharacterData = new Characters { PmcData = pmcLocked } });

            var snapshotCache = new RaidBoardSnapshotCache();
            var provider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                taskIndexProvider,
                new ProfileInventoryCounter(),
                new HideoutCatalogFileService(hideout, jsonUtil),
                snapshotCache,
                jsonUtil: jsonUtil,
                productionCatalog: new HideoutProductionCatalogFileService(hideout, jsonUtil));

            var unlockedResp = provider.Build(unlockedProfileId);
            Assert.Equal(3, unlockedResp.TrackedTemplateCount);
            Assert.Single(unlockedResp.Items, s => s.TemplateId == unlockedIngredientTpl && s.Count == 4 && s.FoundInRaid);
            Assert.Single(unlockedResp.Items, s => s.TemplateId == unlockedToolTpl && s.Count == 1);
            Assert.NotNull(unlockedResp.CashBalances);
            Assert.Equal(200_000, unlockedResp.CashBalances!.Rub);
            Assert.Equal(1_200, unlockedResp.CashBalances.Usd);
            Assert.Equal(350, unlockedResp.CashBalances.Eur);

            // Mutating cash updates ItemsVersion
            roubleStack1.Upd!.StackObjectsCount = 175_000;
            snapshotCache.Clear();
            var updatedCashResp = provider.Build(unlockedProfileId);
            Assert.Equal(225_000, updatedCashResp.CashBalances!.Rub);
            Assert.NotEqual(unlockedResp.ItemsVersion, updatedCashResp.ItemsVersion);

            // Locked profile must NOT track the unlocked recipe templates from profile 1
            var lockedResp = provider.Build(lockedProfileId);
            Assert.Equal(0, lockedResp.TrackedTemplateCount);
            Assert.Empty(lockedResp.Items);
            Assert.Equal(new CashBalancesDto(0, 0, 0), lockedResp.CashBalances);

            // Legacy null CashBalances omits field from JSON
            var legacyResponse = new RequiredItemInventoryResponseDto(
                "1.1.0", "idx", "ver", "2026-01-01T00:00:00Z",
                new TaskStatusProfileDto("p", "P", "Usec", 1),
                0, []);
            Assert.DoesNotContain("cashBalances", JsonSerializer.Serialize(legacyResponse), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void TaskIndexProviderChecksSideCompatibilityCaseInsensitivelyAndInvalidatesStaticCaches()
    {
        var runtimeState = new TaskIndexRuntimeState();
        var provider = new TaskIndexProvider(runtimeState, null!, null!);
        var indexDto = new TaskIndexResponseDto("1.1.0", "idx-side", "2026-01-01T00:00:00Z", 0, new TaskIndexStatsDto(0, 0, 0), []);

        runtimeState.StoreSuccessfulBuild(indexDto, "idx-side", "side=usec|locale=en");
        Assert.True(provider.IsIndexCompatibleWithSide("Usec"));
        Assert.True(provider.IsIndexCompatibleWithSide("USEC"));
        Assert.False(provider.IsIndexCompatibleWithSide("Bear"));
        Assert.False(provider.IsIndexCompatibleWithSide("BEAR"));

        runtimeState.StoreSuccessfulBuild(indexDto, "idx-side", "side=any|locale=en");
        Assert.True(provider.IsIndexCompatibleWithSide("Usec"));
        Assert.True(provider.IsIndexCompatibleWithSide("Bear"));

        TaskIndexProvider.InvalidateDependentStaticCaches();
    }

    private static void AssertStackCounts(
        IReadOnlyList<RequiredItemInventoryStackDto> stacks,
        string templateId,
        long expectedTotal,
        long expectedEquipped)
    {
        var stack = Assert.Single(stacks, s => string.Equals(s.TemplateId, templateId, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expectedTotal, stack.Count);
        Assert.Equal(expectedEquipped, stack.EquippedCount);
    }

    private static SptItem MakeSptItem(
        string id,
        string tpl,
        string? parentId,
        string? slotId,
        int stack = 1,
        bool fir = false)
        => new()
        {
            Id = new MongoId(id),
            Template = new MongoId(tpl),
            ParentId = parentId,
            SlotId = slotId,
            Upd = new Upd
            {
                StackObjectsCount = stack,
                SpawnedInSession = fir,
            },
        };

    private static TestInventoryItem Item(
        string templateId,
        int stack,
        bool foundInRaid,
        int? dogtagLevel = null,
        double? durability = null,
        double? maxDurability = null,
        bool? isEncoded = null)
        => new()
        {
            Tpl = templateId,
            Upd = new TestInventoryUpdate
            {
                StackObjectsCount = stack,
                SpawnedInSession = foundInRaid,
                Dogtag = dogtagLevel.HasValue ? new TestDogtag { Level = dogtagLevel.Value } : null,
                Repairable = durability.HasValue && maxDurability.HasValue
                    ? new TestRepairable { Durability = durability.Value, MaxDurability = maxDurability.Value }
                    : null,
                RecodableComponent = isEncoded.HasValue
                    ? new TestRecodableComponent { IsEncoded = isEncoded.Value }
                    : null,
            },
        };

    private static TaskItemRequirementDto Requirement(string templateId, bool isTaskItem)
        => new([templateId], [templateId], 1, false, "Exact", isTaskItem);

    private static TaskConditionNodeDto Objective(
        string id,
        IReadOnlyList<TaskItemRequirementDto>? requirements,
        List<TaskConditionNodeDto>? children = null)
        => new(
            ObjectiveId: id,
            ConditionId: id,
            RootConditionId: id,
            TaskId: "task",
            Map: null,
            TaskType: "HandoverItem",
            TargetTaskId: null,
            ConditionText: null,
            RequiredCount: null,
            RequiredItems: requirements,
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: children ?? []);

    private sealed class TestInventoryItem
    {
        public string Tpl { get; init; } = string.Empty;

        public TestInventoryUpdate? Upd { get; init; }
    }

    private sealed class TestInventoryUpdate
    {
        public int StackObjectsCount { get; init; }

        public bool SpawnedInSession { get; init; }

        public TestDogtag? Dogtag { get; init; }

        public TestRepairable? Repairable { get; init; }

        public TestRecodableComponent? RecodableComponent { get; init; }
    }

    private sealed class TestDogtag
    {
        public int Level { get; init; }
    }

    private sealed class TestRepairable
    {
        public double Durability { get; init; }

        public double MaxDurability { get; init; }
    }

    private sealed class TestRecodableComponent
    {
        public bool IsEncoded { get; init; }
    }

    internal static TaskIndexProvider CreateTaskIndexProvider(
        TaskTreeIndexResponseDto tree,
        string tempDirectory,
        JsonUtil jsonUtil,
        ISptLogger<NyxRaidCompanionMod> logger,
        ProfileSelectionService? selection = null)
    {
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
        var itemCatalog = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new TaskIndexRewardExtractor(
            displayNameResolver,
            traderLocale,
            hideoutLocale,
            new SkillDisplayNameResolver(displayNameResolver));
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);

        var runtimeState = new TaskIndexRuntimeState();
        var builder = new TaskIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: selection!,
            taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDirectory, "task-visibility.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            taskConfig: null!,
            objectiveMapAssigner: assigner,
            eventTaskCatalogFile: new EventTaskCatalogFileService(
                logger,
                new SptTaskConfigProvider(new QuestConfig
                {
                    MailRedeemTimeHours = [],
                    UsecOnlyQuests = [],
                    BearOnlyQuests = [],
                    ProfileBlacklist = [],
                    ProfileWhitelist = [],
                    WithheldQuests = [],
                    HiddenVariableGates = [],
                    RepeatableQuestTemplates = null!,
                    ShowNonSeasonalEventQuests = false,
                    EventQuests = [],
                    RepeatableQuests = [],
                    LocationIdMap = [],
                })),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            taskAssortUnlockIndex: null!,
            taskServiceUnlockIndex: null!,
            hideoutLocale: hideoutLocale,
            taskProductionUnlockIndex: null!,
            taskSourceReader: null!,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNameResolver);

        var buildPipeline = new TaskIndexBuildPipeline(runtimeState, builder, null!, logger);
        var warmupService = new TaskIndexWarmupService(runtimeState, buildPipeline, logger);
        var provider = new TaskIndexProvider(runtimeState, buildPipeline, warmupService);

        var indexDto = new TaskIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: tree.IndexVersion,
            GeneratedAtUtc: tree.GeneratedAtUtc,
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(tree.Stats.TaskCount, 0, tree.Stats.LeafCount),
            Tasks: []);

        runtimeState.StoreSuccessfulBuild(
            indexDto,
            contentHash: tree.IndexVersion,
            filterSignature: builder.GetCurrentFilterSignature());
        runtimeState.StoreTree(tree, contentHash: tree.IndexVersion);

        return provider;
    }

    private static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
        params SptProfile[] profiles)
    {
        var saveServer = new SaveServer(
            fileUtil: null!,
            saveLoadRouters: [],
            jsonUtil: null!,
            hashUtil: null!,
            profileValidatorService: null!,
            backupService: null!,
            logger: TestLoggerFactory.Create<SaveServer>(),
            coreConfig: null!);
        foreach (var profile in profiles)
        {
            saveServer.AddProfile(profile);
        }

        var profileHelper = new ProfileHelper(
            logger: TestLoggerFactory.Create<ProfileHelper>(),
            templateTable: null!,
            globalTable: null!,
            cloner: null!,
            saveServer: saveServer,
            watermark: null!,
            timeUtil: new TimeUtil(),
            serverLocalisationService: null!,
            inventoryConfig: null!);

        return new SelectedPmcProfileResolver(
            new ProfileSelectionService(
                profileHelper,
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger)));
    }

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
}
