using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Tests.TestSupport;
using NyxsQuestTracker.Server.Util;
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

namespace NyxsQuestTracker.Server.Tests;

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
    public void RelevantTemplateExtractionTraversesChildrenAndExcludesQuestItems()
    {
        var nested = Objective(
            "nested",
            [Requirement("tracked", isQuestItem: false), Requirement("quest-item", isQuestItem: true)]);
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
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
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
    public void ItemsVersionInvalidatesWhenLoadoutOrQuestPouchChangesAndIsOrderIndependent()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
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
            QuestRaidItems:
            [
                new QuestInventoryItemDto("qr-1", "q-tpl-1", "Pocket Watch"),
            ],
            QuestStashItems:
            [
                new QuestInventoryItemDto("qs-1", "q-tpl-2", "Secure Folder"),
            ]);

        var loadoutReordered = new PmcLoadoutSnapshotDto(
            EquippedWeapons: [loadoutA.EquippedWeapons[1], loadoutA.EquippedWeapons[0] with { AttachedMods = [loadoutA.EquippedWeapons[0].AttachedMods[1], loadoutA.EquippedWeapons[0].AttachedMods[0]] }],
            EquippedGear: [loadoutA.EquippedGear[1], loadoutA.EquippedGear[0]],
            CarriedItems: [loadoutA.CarriedItems[1], loadoutA.CarriedItems[0]],
            QuestRaidItems: loadoutA.QuestRaidItems,
            QuestStashItems: loadoutA.QuestStashItems);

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
        var questRaidChanged = loadoutA with { QuestRaidItems = [] };
        var questStashChanged = loadoutA with { QuestStashItems = [] };

        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponModChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, gearChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedSecuredChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, questRaidChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, questStashChanged));
    }

    [Fact]
    public void FullAndUnchangedSnapshotsShareVersionIdentityButOnlyFullCarriesCounts()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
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
        const string questTpl = "590c2e1186f77425357b6101";
        const string craftProductTpl = "590c2e1186f77425357b6102";
        const string craftIngredientTpl = "590c2e1186f77425357b6103";
        const string craftToolTpl = "590c2e1186f77425357b6104";
        const string lockedCraftIngTpl = "590c2e1186f77425357b6105";
        const string repeatableTpl = "590c2e1186f77425357b6106";
        const string armorTpl = "545cdb794bdc2d3a198b456a";

        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-items-craft-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var tree = new QuestTreeIndexResponseDto(
                ApiVersion: "2",
                IndexVersion: $"idx-craft-{Guid.NewGuid():N}",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new QuestTreeIndexStatsDto(2, 1, 1, 0),
                Traders:
                [
                    new QuestTreeTraderDto(
                        "54cb50c76803fa8b248b4571",
                        "Prapor",
                        [
                            new QuestBranchDto(
                                QuestId: "q-craft-check",
                                QuestName: "q-craft-check",
                                Title: "Craft Check",
                                TraderId: "54cb50c76803fa8b248b4571",
                                MinLevel: 1,
                                RequiredSide: "any",
                                PrerequisiteQuestIds: [],
                                StartRequirements: [],
                                Rewards: [],
                                StartingItems: [],
                                FailRewards: [],
                                CompletionState: "Success",
                                AcceptDelaySecondsMin: null,
                                AcceptDelaySecondsMax: null,
                                LeadsTo: [],
                                UnlockedBy: [],
                                LinkedOtherTraderQuests: [],
                                Objectives: [Objective("obj-1", [Requirement(questTpl, isQuestItem: false), Requirement(armorTpl, isQuestItem: false)])],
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

            var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
            var questIndexProvider = CreateQuestIndexProvider(tree, tempDir, jsonUtil, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileWithRepId) }, CharacterData = new Characters { PmcData = pmcWithRepeatable } },
                new SptProfile { ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profilePlainId) }, CharacterData = new Characters { PmcData = pmcPlain } });
            var hideoutCatalog = new HideoutCatalogFileService(hideout, jsonUtil);
            var productionCatalog = new HideoutProductionCatalogFileService(hideout, jsonUtil);
            var snapshotCache = new QuestBoardSnapshotCache();

            // Simulate Scoped provider instances across requests.
            var firstProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                questIndexProvider,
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
                questIndexProvider,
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

    private static QuestItemRequirementDto Requirement(string templateId, bool isQuestItem)
        => new([templateId], [templateId], 1, false, "Exact", isQuestItem);

    private static QuestConditionNodeDto Objective(
        string id,
        IReadOnlyList<QuestItemRequirementDto>? requirements,
        List<QuestConditionNodeDto>? children = null)
        => new(
            ObjectiveId: id,
            ConditionId: id,
            RootConditionId: id,
            QuestId: "quest",
            Map: null,
            QuestType: "HandoverItem",
            TargetQuestId: null,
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

    private static QuestIndexProvider CreateQuestIndexProvider(
        QuestTreeIndexResponseDto tree,
        string tempDirectory,
        JsonUtil jsonUtil,
        ISptLogger<NyxsQuestTrackerMod> logger)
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
        var questLocale = new QuestLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            questLocale,
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback),
            new LocaleDiagnosticsService(localeCatalog, questLocale));
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
        var rewardExtractor = new QuestIndexRewardExtractor(
            displayNameResolver,
            traderLocale,
            hideoutLocale,
            new SkillDisplayNameResolver(displayNameResolver));
        var assigner = new ObjectiveMapAssigner(
            new ObjectiveMapTables(
                QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto()),
                SptLocationMapSignalCatalog.CreateForTests(),
                mapLocale),
            mapLocale);

        var runtimeState = new QuestIndexRuntimeState();
        var builder = new QuestIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: null!,
            questVisibility: new QuestVisibilityStore(logger, IOPath.Combine(tempDirectory, "quest-visibility.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            questConfig: null!,
            objectiveMapAssigner: assigner,
            eventQuestCatalogFile: new EventQuestCatalogFileService(
                logger,
                new QuestConfig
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
                }),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            questAssortUnlockIndex: null!,
            questServiceUnlockIndex: null!,
            hideoutLocale: hideoutLocale,
            questProductionUnlockIndex: null!,
            questSourceReader: null!,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNameResolver);

        var buildCache = new QuestIndexBuildCache(runtimeState, builder, logger);
        var buildPipeline = new QuestIndexBuildPipeline(buildCache, runtimeState, builder, null!, logger, null!);
        var warmupService = new QuestIndexWarmupService(runtimeState, buildPipeline, buildCache, logger);
        var provider = new QuestIndexProvider(runtimeState, null!, buildPipeline, warmupService, displayNameResolver);

        var indexDto = new QuestIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: tree.IndexVersion,
            GeneratedAtUtc: tree.GeneratedAtUtc,
            BuildDurationMs: 0,
            Stats: new QuestIndexStatsDto(tree.Stats.QuestCount, 0, tree.Stats.LeafCount),
            Quests: []);
        var diagnostics = new ConditionDiagnosticsResponseDto(
            tree.GeneratedAtUtc,
            new MapCatalogDiagnosticsDto(false, null, 0),
            [],
            new Dictionary<string, int>(),
            new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
        var minLevelDiagnostics = new MinLevelDiagnosticsResponseDto(tree.GeneratedAtUtc, 79, 0, []);

        runtimeState.StoreSuccessfulBuild(
            indexDto,
            contentHash: tree.IndexVersion,
            filterSignature: builder.GetCurrentFilterSignature(),
            diagnostics,
            minLevelDiagnostics);
        runtimeState.StoreTree(tree, contentHash: tree.IndexVersion);

        return provider;
    }

    private static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxsQuestTrackerMod> logger,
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
