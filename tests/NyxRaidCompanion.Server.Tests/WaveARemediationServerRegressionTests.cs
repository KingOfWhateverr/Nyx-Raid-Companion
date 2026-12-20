using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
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
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class WaveARemediationServerRegressionTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string SparkPlugTpl = "590a3c0a86f774385a33c450";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private const string Dorm206KeyTpl = "5938603e86f77435642354f4";
    private const string BearDogtagTpl = "59f32bb586f774757e1e8442";
    private const string UsecDogtagTpl = "59f32c3b86f77472a31742f0";
    private static readonly string[] s_eodEditions = ["edge_of_darkness"];
    private static readonly string[] s_pureHandInTaskIds =
    [
        "5d25e4b786f77408251c4bfc", // Fishing Place
        "5edac34d0bb72a50635c2bfa", // Colleagues - Part 3
        "5c51aac186f77432ea65c552", // Collector
        "6672ec2a2b6f3b71be794cc5", // A Key to Salvation
    ];

    [Fact]
    public void TaskStatusVersionCacheForwardsTargetItemTplsForCarRepairDisjointPairing()
    {
        const string carRepairId = "59675d6c86f7740a842fc482";
        var tree = new TaskTreeIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "idx-car-repair-tree",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskTreeIndexStatsDto(1, 1, 4, 0),
            Traders:
            [
                new TaskTreeTraderDto(
                    TraderId: PraporId,
                    Name: "Therapist",
                    Tasks:
                    [
                        CreateTreeTask(
                            carRepairId,
                            objectives:
                            [
                                CreateItemNode(carRepairId, "obj-0", "c-find-batt", "FindItem", CarBatteryTpl, 4),
                                CreateItemNode(carRepairId, "obj-1", "c-find-plug", "FindItem", SparkPlugTpl, 8),
                                CreateItemNode(carRepairId, "obj-2", "c-hand-batt", "HandoverItem", CarBatteryTpl, 4),
                                CreateItemNode(carRepairId, "obj-3", "c-hand-plug", "HandoverItem", SparkPlugTpl, 8),
                            ]),
                    ]),
            ]);

        var projection = new TaskStatusVersionCache().GetOrCreateProjection(tree);
        var derived = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "sv-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: ProfileAId,
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 25,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [carRepairId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [carRepairId] = ["c-find-batt", "c-hand-batt"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(derived.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[1].Quantity);
    }

    [Fact]
    public void MultiRootItemRewardAndSeparateItemGrantsAggregateAccuratelyAndMergeIdempotently()
    {
        var (extractor, _, _) = CreateRewardExtractorStack();

        // H-01: Multi-root Item reward with value: 4 and 4 root items (StackObjectsCount: 1) -> Amount == 4 (NOT 16!)
        using var multiRootDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  {
                    "type": "Item",
                    "value": 4,
                    "findInRaid": true,
                    "items": [
                      { "_id": "r1", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r2", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r3", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "r4", "_tpl": "{{AmmoTpl}}", "upd": { "StackObjectsCount": 1 } },
                      { "_id": "child-1", "_tpl": "590c2e1186f77425357b6124", "parentId": "r1", "slotId": "mod" }
                    ]
                  }
                ]
              }
            }
            """);

        var multiRootRewards = extractor.ExtractTaskSuccessRewards(multiRootDoc.RootElement, PraporId);
        var multiRootItem = Assert.Single(multiRootRewards);
        Assert.Equal("Item", multiRootItem.Type);
        Assert.Equal(4, multiRootItem.Amount);
        Assert.True(multiRootItem.FindInRaid);

        // M-02: Three separate Item grants of 1x LEDX in rewards.Success (Payback) aggregate to Amount == 3,
        // and MergeRewards(rewards, rewards) remains idempotent.
        using var paybackDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-1", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  },
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-2", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  },
                  {
                    "type": "Item",
                    "value": 1,
                    "findInRaid": true,
                    "items": [ { "_id": "ledx-3", "_tpl": "{{LedxTpl}}", "upd": { "StackObjectsCount": 1 } } ]
                  }
                ]
              }
            }
            """);

        var paybackRewards = extractor.ExtractTaskSuccessRewards(paybackDoc.RootElement, PraporId);
        var ledxReward = Assert.Single(paybackRewards);
        Assert.Equal("Item", ledxReward.Type);
        Assert.Equal("LEDX Skin Transilluminator", ledxReward.Label);
        Assert.Equal(3, ledxReward.Amount);
        Assert.Equal("3x LEDX Skin Transilluminator", $"{ledxReward.Amount}x {ledxReward.Label}");

        var mergedIdempotent = extractor.MergeRewards(paybackRewards, paybackRewards);
        var mergedLedx = Assert.Single(mergedIdempotent);
        Assert.Equal(3, mergedLedx.Amount);
        Assert.Equal("LEDX Skin Transilluminator", mergedLedx.Label);
    }

    [Fact]
    public void StartedProductionSchemeDeduplicatesAgainstDerivedHideoutProductionUnlockWithSourceItemTpl()
    {
        const string taskId = "660000000000000000000001";
        var (extractor, localeCatalog, displayNames) = CreateRewardExtractorStack();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var jsonUtil = CreateJsonUtil();

        var hideout = CreateHideoutTable();
        hideout.Production!.Recipes!.Add(CreateRecipe(
            id: "770000000000000000000001",
            areaType: HideoutAreas.Workbench,
            endProductTpl: AmmoTpl,
            locked: true,
            requirements:
            [
                new Requirement { Type = "Area", AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2 },
                new Requirement { Type = "QuestComplete", QuestId = new MongoId(taskId) },
            ]));

        var unlockIndex = new HideoutTaskProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            displayNames);

        using var taskDoc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Started": [
                  {
                    "type": "ProductionScheme",
                    "traderId": 10,
                    "loyaltyLevel": 2,
                    "items": [ { "_id": "prod-root", "_tpl": "{{AmmoTpl}}" } ]
                  }
                ]
              }
            }
            """);

        var startedUnlocks = extractor.ExtractTaskStartedUnlockRewards(taskDoc.RootElement, PraporId);
        var startedScheme = Assert.Single(startedUnlocks);
        Assert.Equal("Started", startedScheme.Stage);
        Assert.Equal(AmmoTpl, startedScheme.SourceItemTpl);

        var derivedUnlocks = unlockIndex.GetRewardsForTask(taskId);
        var derivedScheme = Assert.Single(derivedUnlocks);
        Assert.Null(derivedScheme.Stage);
        Assert.Equal(AmmoTpl, derivedScheme.SourceItemTpl);

        var merged = extractor.MergeRewards(Array.Empty<TaskRewardDto>(), startedUnlocks, derivedUnlocks);
        var single = Assert.Single(merged);
        Assert.Equal("ProductionScheme", single.Type);
        Assert.Equal("Started", single.Stage);
        Assert.Equal(AmmoTpl, single.SourceItemTpl);
    }

    [Fact]
    public void EditionRestrictedRewardsAndTraderStandingResetLocalizationRespectProfileEditionAndActiveLocale()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave-a-locale-");
        try
        {
            var (extractor, localeCatalog, _, settingsStore) = CreateSwitchableLocaleRewardExtractor(tempDir.FullName);

            // M-05: availableInGameEditions filters by profileEdition
            using var editionDoc = JsonDocument.Parse($$"""
                {
                  "rewards": {
                    "Success": [
                      {
                        "type": "Experience",
                        "value": 5000
                      },
                      {
                        "type": "Item",
                        "value": 1,
                        "availableInGameEditions": ["edge_of_darkness"],
                        "items": [ { "_id": "eod-item", "_tpl": "{{LedxTpl}}" } ]
                      }
                    ]
                  }
                }
                """);

            var standardRewards = extractor.ExtractTaskSuccessRewards(editionDoc.RootElement, PraporId, profileEdition: "standard");
            Assert.Single(standardRewards);
            Assert.Equal("Experience", standardRewards[0].Type);

            var eodRewards = extractor.ExtractTaskSuccessRewards(editionDoc.RootElement, PraporId, profileEdition: "edge_of_darkness");
            Assert.Equal(2, eodRewards.Count);
            Assert.Contains(eodRewards, static r => r.Type == "Item" && r.SourceItemTpl == LedxTpl);

            // L-02: TraderStandingReset formats localized non-English text when ActiveLocaleCode switches
            using var resetDoc = JsonDocument.Parse($$"""
                {
                  "rewards": {
                    "Fail": [
                      {
                        "type": "TraderStandingReset",
                        "target": "{{PraporId}}",
                        "value": 0.2
                      }
                    ]
                  }
                }
                """);

            var enReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal("Prapor reputation resets to 0.2", enReset.Label);

            settingsStore.Save(new LocaleSettingsStore.LocaleSettingsDto("fr"));
            localeCatalog.Refresh();
            Assert.Equal("fr", localeCatalog.ActiveLocaleCode);
            var frReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal(ServerPhraseCatalog.Format("fr", "reward.traderStandingReset", "Prapor", "0.2"), frReset.Label);
            Assert.NotEqual(enReset.Label, frReset.Label);

            settingsStore.Save(new LocaleSettingsStore.LocaleSettingsDto("ru"));
            localeCatalog.Refresh();
            Assert.Equal("ru", localeCatalog.ActiveLocaleCode);
            var ruReset = Assert.Single(extractor.ExtractTaskFailRewards(resetDoc.RootElement, PraporId));
            Assert.Equal(ServerPhraseCatalog.Format("ru", "reward.traderStandingReset", "Прапор", "0.2"), ruReset.Label);
            Assert.NotEqual(enReset.Label, ruReset.Label);
            Assert.NotEqual(frReset.Label, ruReset.Label);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TaskFailRuleExtractorPreservesOuterCounterThresholdAlongsideChildArenaMatchPlaceValue()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "fail-to-great-heights-p4",
              "conditionType": "CounterCreator",
              "value": 4,
              "counter": {
                "id": "fail-counter",
                "conditions": [
                  {
                    "id": "fail-arena-mode",
                    "conditionType": "ArenaGameMode",
                    "target": ["TeamFight", "BlastGang"]
                  },
                  {
                    "id": "fail-arena-place",
                    "conditionType": "ArenaMatchPlace",
                    "compareMethod": ">",
                    "value": 1
                  }
                ]
              }
            }
            """);

        var extractor = new TaskFailRuleExtractor();
        var rule = Assert.Single(extractor.Extract([doc.RootElement]));

        Assert.Equal("ArenaPlacement", rule.TriggerKind);
        Assert.Equal(">", rule.CompareMethod);
        Assert.Equal(1d, rule.Value);
        Assert.Equal(4, rule.CounterThreshold);
    }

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

        var standardSnapshot = CreateHideoutProvider(hideout, standardPoweredPmc, ProfileAId, "standard", jsonUtil)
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

        var eodSnapshot = CreateHideoutProvider(hideout, eodUnpoweredPmc, ProfileBId, "edge_of_darkness", jsonUtil)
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

    [Fact]
    public void ShippedTaskKeysExcludePureHandInTasksAndExfilCatalogClearsPlaceholderRequiredSlot()
    {
        var path = IOPath.Combine(AppContext.BaseDirectory, "Assets", "task-keys.json");
        var dto = JsonSerializer.Deserialize<TaskKeyFileDto>(File.ReadAllText(path));
        Assert.NotNull(dto);

        var catalog = new TaskKeyCatalog(TestLoggerFactory.Create<NyxRaidCompanionMod>());
        foreach (var taskId in s_pureHandInTaskIds)
        {
            Assert.False(dto.Tasks.ContainsKey(taskId), $"task-keys.json must not include pure hand-in task {taskId}");
            Assert.Empty(catalog.GetEntriesForTask(taskId));
        }

        // M-07: SptMapExfilCatalog clears placeholder RequiredSlot = FirstPrimaryWeapon when PassageRequirement == None
        var locationBase = System.Activator.CreateInstance<LocationBase>() with
        {
            Id = "bigmap",
            Exits =
            [
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "ZB-1011",
                    PassageRequirement = RequirementState.None,
                    RequiredSlot = EquipmentSlots.FirstPrimaryWeapon,
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "EXFIL_vent",
                    PassageRequirement = RequirementState.Empty,
                    RequiredSlot = EquipmentSlots.Backpack,
                    EligibleForPMC = true,
                },
            ],
        };

        var exfils = SptMapExfilCatalog.ExtractExfils(locationBase, localeCatalog: null, displayNameResolver: null);
        var zb1011 = Assert.Single(exfils, static e => e.ExitName == "ZB-1011");
        Assert.Equal("None", zb1011.PassageRequirement);
        Assert.Null(zb1011.RequiredSlot);

        var vent = Assert.Single(exfils, static e => e.ExitName == "EXFIL_vent");
        Assert.Equal("Empty", vent.PassageRequirement);
        Assert.Equal("Backpack", vent.RequiredSlot);
    }

    [Fact]
    public void TaskNotesStoreBacksUpCorruptFileAndSurvivesTransientExclusiveFileLockWithoutDataLoss()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave-a-store-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            // 1) Corrupt notes.json creates a .corrupt.*.bak backup before any overwrite.
            var corruptPath = IOPath.Combine(tempDir.FullName, "corrupt-notes.json");
            File.WriteAllText(corruptPath, "{not-valid-json");

            var corruptStore = new TaskNotesStore(corruptPath, logger);
            Assert.Throws<IOException>(() => corruptStore.GetNotes(ProfileAId));

            corruptStore.SetNote(ProfileAId, "task-recovered", "Fresh note");
            var backups = Directory.GetFiles(tempDir.FullName, "corrupt-notes.json.corrupt.*.bak");
            var backupPath = Assert.Single(backups);
            Assert.Equal("{not-valid-json", File.ReadAllText(backupPath));
            Assert.Equal("Fresh note", new TaskNotesStore(corruptPath, logger).GetNotes(ProfileAId)["task-recovered"]);

            // 2) Transient locked file read (FileShare.None) does NOT latch empty state or overwrite other profiles' notes.
            var lockedPath = IOPath.Combine(tempDir.FullName, "locked-notes.json");
            var seedStore = new TaskNotesStore(lockedPath, logger);
            seedStore.SetNote(ProfileAId, "task-a", "Preserve Alpha");

            var readerWriterStore = new TaskNotesStore(lockedPath, logger);
            using (var exclusiveLock = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => readerWriterStore.GetNotes(ProfileAId));
                Assert.Throws<IOException>(() => readerWriterStore.SetNote(ProfileBId, "task-b", "Attempt while locked"));
            }

            // Once lock is released, the same store instance reloads ProfileA's note and preserves it when writing ProfileB.
            Assert.Equal("Preserve Alpha", readerWriterStore.GetNotes(ProfileAId)["task-a"]);
            readerWriterStore.SetNote(ProfileBId, "task-b", "Saved Bravo");

            var verifiedDiskStore = new TaskNotesStore(lockedPath, logger);
            Assert.Equal("Preserve Alpha", verifiedDiskStore.GetNotes(ProfileAId)["task-a"]);
            Assert.Equal("Saved Bravo", verifiedDiskStore.GetNotes(ProfileBId)["task-b"]);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SettingsEndpointsPreserveInitializedFlagEnforceNoteLimit409AndRejectArrayProfilePayloadWith400()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave-a-settings-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var pinsPath = IOPath.Combine(tempDir.FullName, "pins.json");
            var notesPath = IOPath.Combine(tempDir.FullName, "notes.json");
            var pinsStore = new PinnedTasksStore(logger, pinsPath);
            var notesStore = new TaskNotesStore(notesPath, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                CreateSptProfile(ProfileAId, "Alpha", "Usec", 25, "standard"),
                CreateSptProfile(ProfileBId, "Bravo", "Bear", 30, "edge_of_darkness"));

            var services = new ServiceCollection();
            services.AddSingleton(pinsStore);
            services.AddSingleton(notesStore);
            services.AddSingleton(profileResolver);
            await using var provider = services.BuildServiceProvider();

            // Uninitialized profile initially reports initialized: false for both pins and notes.
            var initialPinsGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandlePinsGetAsync(initialPinsGet, logger);
            using (var doc = ReadResponseJson(initialPinsGet))
            {
                Assert.False(doc.RootElement.GetProperty("initialized").GetBoolean());
            }

            var initialNotesGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandleNotesGetAsync(initialNotesGet, logger);
            using (var doc = ReadResponseJson(initialNotesGet))
            {
                Assert.False(doc.RootElement.GetProperty("initialized").GetBoolean());
            }

            // H-14: Initialize pins, then clear all pins -> GET /api/settings/pins still reports initialized: true.
            var initPinsPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedTaskIds":["q1"],"pinnedHideoutTargets":["10:1"],"pinnedCraftIds":["c1"]}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(initPinsPost, logger);
            Assert.Equal(StatusCodes.Status200OK, initPinsPost.Response.StatusCode);

            var clearPinsPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedTaskIds":[],"pinnedHideoutTargets":[],"pinnedCraftIds":[]}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(clearPinsPost, logger);
            Assert.Equal(StatusCodes.Status200OK, clearPinsPost.Response.StatusCode);

            var clearedPinsGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandlePinsGetAsync(clearedPinsGet, logger);
            using (var doc = ReadResponseJson(clearedPinsGet))
            {
                Assert.True(doc.RootElement.GetProperty("initialized").GetBoolean());
                Assert.Empty(doc.RootElement.GetProperty("pinnedTaskIds").EnumerateArray());
                Assert.Empty(doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray());
                Assert.Empty(doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray());
            }

            Assert.True(new PinnedTasksStore(logger, pinsPath).HasProfileEntry(ProfileAId));

            // H-14: Initialize notes, then clear all notes -> GET /api/settings/notes still reports initialized: true.
            var initNotesPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"q1","note":"First note"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(initNotesPost, logger);
            Assert.Equal(StatusCodes.Status200OK, initNotesPost.Response.StatusCode);

            var clearNotesPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"q1","note":""}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(clearNotesPost, logger);
            Assert.Equal(StatusCodes.Status200OK, clearNotesPost.Response.StatusCode);

            var clearedNotesGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandleNotesGetAsync(clearedNotesGet, logger);
            using (var doc = ReadResponseJson(clearedNotesGet))
            {
                Assert.True(doc.RootElement.GetProperty("initialized").GetBoolean());
                Assert.Empty(doc.RootElement.GetProperty("notes").EnumerateObject());
            }

            Assert.True(new TaskNotesStore(notesPath, logger).HasProfileEntry(ProfileAId));

            // L-11: Adding a 501st note returns HTTP 409 with error == "note_limit_reached".
            var maxNotes = Enumerable.Range(1, TaskNotesStore.MaxNotesPerProfile)
                .ToDictionary(static i => $"task-{i:D4}", static i => $"Note {i}");
            notesStore.ReplaceNotes(ProfileAId, maxNotes);

            var updateExistingPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"task-0001","note":"Updated existing"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(updateExistingPost, logger);
            Assert.Equal(StatusCodes.Status200OK, updateExistingPost.Response.StatusCode);

            var note501Post = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"task-0501","note":"Overflow"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(note501Post, logger);
            Assert.Equal(StatusCodes.Status409Conflict, note501Post.Response.StatusCode);
            using (var doc = ReadResponseJson(note501Post))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("note_limit_reached", doc.RootElement.GetProperty("error").GetString());
            }

            // L-12: POST /api/settings/profile with JSON array [] returns HTTP 400 (invalid_json), NOT 500.
            var arrayProfilePost = CreateJsonPostContext(provider, "[]");
            await RaidBoardSettingsEndpoints.HandleProfilePostAsync(arrayProfilePost, logger);
            Assert.Equal(StatusCodes.Status400BadRequest, arrayProfilePost.Response.StatusCode);
            using (var doc = ReadResponseJson(arrayProfilePost))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_json", doc.RootElement.GetProperty("error").GetString());
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TaskIndexRuntimeStateBlocksFailedToReadyOverwriteAndRetainsMultiFilterTreesSimultaneously()
    {
        var state = new TaskIndexRuntimeState();

        // H-08: TryMarkReady(opId) returns false and cannot overwrite BuildState.Failed back to Ready.
        Assert.True(state.TryBeginBuild(blockIfReady: false, out var opId));
        state.MarkFailed("fatal index error");
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, state.GetBuildStateSnapshot().State);

        Assert.False(state.TryMarkReady(opId));
        var afterAttempt = state.GetBuildStateSnapshot();
        Assert.Equal(TaskIndexRuntimeState.BuildState.Failed, afterAttempt.State);
        Assert.Equal("fatal index error", afterAttempt.LastError);

        // H-09: Multi-filter cache retains both USEC|standard and BEAR|edge_of_darkness trees simultaneously.
        const string usecFilter = "side=usec|standard";
        const string bearFilter = "side=bear|edge_of_darkness";
        var usecIndex = CreateEmptyIndex("idx-usec-std");
        var bearIndex = CreateEmptyIndex("idx-bear-eod");
        var usecTree = CreateEmptyTree("idx-usec-std");
        var bearTree = CreateEmptyTree("idx-bear-eod");

        state.StoreSuccessfulBuild(usecIndex, "hash-usec-std", usecFilter);
        state.StoreTree(usecFilter, "hash-usec-std", usecTree);

        state.StoreSuccessfulBuild(bearIndex, "hash-bear-eod", bearFilter);
        state.StoreTree(bearFilter, "hash-bear-eod", bearTree);

        Assert.True(state.TryGetCachedIndex(usecFilter, out var cachedUsecIndex));
        Assert.True(state.TryGetCachedIndex(bearFilter, out var cachedBearIndex));
        Assert.Same(usecIndex, cachedUsecIndex);
        Assert.Same(bearIndex, cachedBearIndex);

        Assert.True(state.TryGetCachedTreeForFilter(usecFilter, out var cachedUsecTree));
        Assert.True(state.TryGetCachedTreeForFilter(bearFilter, out var cachedBearTree));
        Assert.Same(usecTree, cachedUsecTree);
        Assert.Same(bearTree, cachedBearTree);
    }

    [Fact]
    public void FractionalSkillXpFloorsToWholePointsWithoutPrematureLevelPromotion()
    {
        Assert.Equal(399, SkillProgressMath.WholeXp(399.6d));
        Assert.Equal(3, SkillProgressMath.LevelFromTotalXp(SkillProgressMath.WholeXp(399.6d)));

        var pmc = new
        {
            Skills = new
            {
                Common = new[]
                {
                    new
                    {
                        Id = "Strength",
                        Progress = 399.6d,
                    },
                },
            },
        };

        var extracted = PmcProfileReader.ExtractSkillXp(pmc);
        Assert.Equal(399, extracted["Strength"]);
        Assert.Equal(3, SkillProgressMath.LevelFromTotalXp(extracted["Strength"]));
    }

    [Fact]
    public void InventoryCounterAndOwnedKeysExcludeHideoutAreaStashesAndQuestRaidItemsAndPopulateDogtagSide()
    {
        const string stashRoot = "660000000000000000000001";
        const string equipmentRoot = "660000000000000000000002";
        const string questRaidRoot = "660000000000000000000003";
        const string questStashRoot = "660000000000000000000004";
        const string mannequinRoot = "660000000000000000000005";
        const string mannequinRig = "660000000000000000000006";

        var pmc = new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(stashRoot),
                Equipment = new MongoId(equipmentRoot),
                QuestRaidItems = new MongoId(questRaidRoot),
                QuestStashItems = new MongoId(questStashRoot),
                HideoutAreaStashes = new Dictionary<string, MongoId>
                {
                    ["PlaceOfFame"] = new MongoId(mannequinRoot),
                },
                Items =
                [
                    new SptItem { Id = new MongoId(stashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
                    new SptItem { Id = new MongoId(equipmentRoot), Template = new MongoId("55d7217a4bdc2d86028b456d") },
                    new SptItem { Id = new MongoId(questRaidRoot), Template = new MongoId("5963866286f7747bf429b572") },
                    new SptItem { Id = new MongoId(questStashRoot), Template = new MongoId("5963866b86f7747bfa1c4462") },
                    new SptItem { Id = new MongoId(mannequinRoot), Template = new MongoId("64381b582bb1c50236000001") },
                    new SptItem { Id = new MongoId(mannequinRig), Template = new MongoId("544a5caa4bdc2d1a388b4568"), ParentId = mannequinRoot, SlotId = "TacticalVest" },

                    // Valid stash items: 2x CarBattery, 1x Dorm206 key, 1x USEC dogtag, 1x BEAR dogtag
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000010"),
                        Template = new MongoId(CarBatteryTpl),
                        ParentId = stashRoot,
                        SlotId = "hideout",
                        Upd = new Upd { StackObjectsCount = 2, SpawnedInSession = true },
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000011"),
                        Template = new MongoId(Dorm206KeyTpl),
                        ParentId = stashRoot,
                        SlotId = "hideout",
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000012"),
                        Template = new MongoId(UsecDogtagTpl),
                        ParentId = stashRoot,
                        SlotId = "hideout",
                        Upd = new Upd
                        {
                            SpawnedInSession = true,
                            Dogtag = new UpdDogtag { Level = 25, Side = DogtagSide.Usec },
                        },
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000013"),
                        Template = new MongoId(BearDogtagTpl),
                        ParentId = stashRoot,
                        SlotId = "hideout",
                        Upd = new Upd
                        {
                            SpawnedInSession = true,
                            Dogtag = new UpdDogtag { Level = 30, Side = DogtagSide.Bear },
                        },
                    },

                    // Excluded items under HideoutAreaStashes (direct & nested) and QuestRaidItems
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000020"),
                        Template = new MongoId(CarBatteryTpl),
                        ParentId = mannequinRig,
                        SlotId = "main",
                        Upd = new Upd { StackObjectsCount = 5, SpawnedInSession = true },
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000021"),
                        Template = new MongoId(CarBatteryTpl),
                        ParentId = questRaidRoot,
                        SlotId = "hideout",
                        Upd = new Upd { StackObjectsCount = 3, SpawnedInSession = true },
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000022"),
                        Template = new MongoId(Dorm206KeyTpl),
                        ParentId = mannequinRig,
                        SlotId = "main",
                    },
                    new SptItem
                    {
                        Id = new MongoId("660000000000000000000023"),
                        Template = new MongoId(Dorm206KeyTpl),
                        ParentId = questRaidRoot,
                        SlotId = "hideout",
                    },
                ],
            },
        };

        var parsedInventory = PmcProfileReader.ReadInventory(pmc);
        var relevantTpls = new HashSet<string>(
            [CarBatteryTpl, UsecDogtagTpl, BearDogtagTpl],
            StringComparer.OrdinalIgnoreCase);

        var counter = new ProfileInventoryCounter();
        var stacks = counter.CountRelevantItems(parsedInventory, relevantTpls, itemTemplateCatalog: null, equippedItemIds: null);

        var batteryStack = Assert.Single(stacks, static s => s.TemplateId == CarBatteryTpl);
        Assert.Equal(2L, batteryStack.Count);

        var usecDogtag = Assert.Single(stacks, static s => s.TemplateId == UsecDogtagTpl);
        Assert.Equal("USEC", usecDogtag.DogtagSide);
        Assert.Equal(25, usecDogtag.DogtagLevel);

        var bearDogtag = Assert.Single(stacks, static s => s.TemplateId == BearDogtagTpl);
        Assert.Equal("BEAR", bearDogtag.DogtagSide);
        Assert.Equal(30, bearDogtag.DogtagLevel);

        var trackedKeys = new HashSet<string>([Dorm206KeyTpl], StringComparer.OrdinalIgnoreCase);
        var ownedKeys = OwnedKeyStatusExtractor.Extract(parsedInventory, trackedKeys, itemTemplateCatalog: null);
        var dorm206 = Assert.Single(ownedKeys);
        Assert.Equal(1, dorm206.InStashCount);
        Assert.Equal(0, dorm206.InPouchCount);
        Assert.Equal(0, dorm206.CarriedCount);
    }

    [Fact]
    public async Task IndexEndpoint503SerializesCamelCaseStateAndUiImageAssetsHonorWeakAndMultiValueIfNoneMatch()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

        // M-14: RaidBoardIndexEndpoints 503 building response serializes lowercase "state": { "state": "Building" }.
        var runtimeState = new TaskIndexRuntimeState();
        Assert.True(runtimeState.TryBeginBuild(blockIfReady: false));
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var indexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        await using (var indexServices = new ServiceCollection()
            .AddSingleton(indexProvider)
            .BuildServiceProvider())
        {
            var indexContext = CreateGetContext(indexServices);
            await RaidBoardIndexEndpoints.HandleIndexTreeAsync(indexContext, logger);

            Assert.Equal(StatusCodes.Status503ServiceUnavailable, indexContext.Response.StatusCode);
            using var doc = ReadResponseJson(indexContext);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("index_unavailable_building", doc.RootElement.GetProperty("error").GetString());
            var stateElement = doc.RootElement.GetProperty("state");
            Assert.Equal("Building", stateElement.GetProperty("state").GetString());
            Assert.False(stateElement.TryGetProperty("State", out _));
        }

        // L-13: RaidBoardUiEndpoints image asset response honors weak W/"..." and comma-separated If-None-Match lists.
        var tempDir = Directory.CreateTempSubdirectory("nrc-wave-a-etag-");
        try
        {
            var avatarPath = IOPath.Combine(tempDir.FullName, "prapor.png");
            File.WriteAllBytes(avatarPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            var tradersTable = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader
                {
                    Base = new TraderBase { Avatar = "/files/trader/prapor.png" },
                    Assort = new TraderAssort(),
                    Dialogue = [],
                    QuestAssort = [],
                },
            };
            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/trader/prapor", avatarPath);
            var traderAvatars = new TraderAvatarResolver(tradersTable, imageRoutes, new FileUtil());

            await using var uiServices = new ServiceCollection()
                .AddSingleton(traderAvatars)
                .BuildServiceProvider();

            var initialRequest = CreateGetContext(uiServices);
            initialRequest.Request.RouteValues["traderId"] = PraporId;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(initialRequest);
            Assert.Equal(StatusCodes.Status200OK, initialRequest.Response.StatusCode);
            var etag = initialRequest.Response.Headers.ETag.ToString();
            Assert.StartsWith("W/\"", etag, StringComparison.Ordinal);
            var strongPart = etag[2..];

            var weakRequest = CreateGetContext(uiServices);
            weakRequest.Request.RouteValues["traderId"] = PraporId;
            weakRequest.Request.Headers.IfNoneMatch = etag;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(weakRequest);
            Assert.Equal(StatusCodes.Status304NotModified, weakRequest.Response.StatusCode);

            var strongRequest = CreateGetContext(uiServices);
            strongRequest.Request.RouteValues["traderId"] = PraporId;
            strongRequest.Request.Headers.IfNoneMatch = strongPart;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(strongRequest);
            Assert.Equal(StatusCodes.Status304NotModified, strongRequest.Response.StatusCode);

            var listRequest = CreateGetContext(uiServices);
            listRequest.Request.RouteValues["traderId"] = PraporId;
            listRequest.Request.Headers.IfNoneMatch = $"\"stale-1\", {etag}, \"stale-2\"";
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(listRequest);
            Assert.Equal(StatusCodes.Status304NotModified, listRequest.Response.StatusCode);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static (TaskIndexRewardExtractor Extractor, SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNames)
        CreateRewardExtractorStack()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var english = new GlobalLocaleDictionary
        {
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
            ["hideout_area_10_name"] = "Workbench",
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => english, cacheValue: true),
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
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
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
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        var extractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames),
            new ServerPhraseCatalog(localeCatalog));

        return (extractor, localeCatalog, displayNames);
    }

    private static (
        TaskIndexRewardExtractor Extractor,
        SptLocaleCatalog LocaleCatalog,
        SptDisplayNameResolver DisplayNames,
        LocaleSettingsStore SettingsStore)
        CreateSwitchableLocaleRewardExtractor(string settingsDir)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var enDict = new GlobalLocaleDictionary
        {
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var frDict = new GlobalLocaleDictionary
        {
            [$"{PraporId} Nickname"] = "Prapor",
        };
        var ruDict = new GlobalLocaleDictionary
        {
            [$"{PraporId} Nickname"] = "Прапор",
        };

        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => enDict, cacheValue: true),
                ["fr"] = new LazyLoad<GlobalLocaleDictionary>(() => frDict, cacheValue: true),
                ["ru"] = new LazyLoad<GlobalLocaleDictionary>(() => ruDict, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                ["fr"] = "Français",
                ["ru"] = "Русский",
            },
        };
        var localeService = new LocaleService(
            TestLoggerFactory.Create<LocaleService>(),
            localeTable,
            new LocaleConfig
            {
                GameLocale = "en",
                ServerLocale = "en",
                ServerSupportedLocales = ["en", "fr", "ru"],
                Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            });
        var discovery = new SptGlobalLocaleDiscovery(localeTable);
        var settingsStore = new LocaleSettingsStore(
            logger,
            discovery,
            static () => "en",
            IOPath.Combine(settingsDir, "locale.json"));
        var localeCatalog = new SptLocaleCatalog(logger, localeService, settingsStore);
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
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
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        var extractor = new TaskIndexRewardExtractor(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames),
            new ServerPhraseCatalog(localeCatalog));

        return (extractor, localeCatalog, displayNames, settingsStore);
    }

    private static ProfileHideoutProgressSnapshotProvider CreateHideoutProvider(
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

        var globalDict = new GlobalLocaleDictionary
        {
            ["hideout_area_10_name"] = "Workbench",
            [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
            [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
            [$"{CarBatteryTpl} Name"] = "Car battery",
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
        typeof(TemplateTable).GetProperty(nameof(TemplateTable.Items))!.SetValue(
            templateTable,
            new Dictionary<MongoId, TemplateItem>());
        var itemCatalog = new SptItemTemplateCatalog(templateTable);
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var display = new SptDisplayNameResolver(
            localeCatalog,
            new TaskLocaleTextResolver(localeCatalog),
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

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

    private static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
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
        var activityService = new ProfileActivityService(new TimeUtil(), saveServer);
        var activeTracker = new ActiveProfileTracker(activityService);
        var selectionService = new ProfileSelectionService(profileHelper, activeTracker, new SelectedProfileStore(logger));
        return new SelectedPmcProfileResolver(selectionService);
    }

    private static SptProfile CreateSptProfile(string profileId, string nickname, string side, int level, string edition)
        => new()
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(profileId),
                Edition = edition,
            },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new SptInfo
                    {
                        Nickname = nickname,
                        Side = side,
                        Level = level,
                        GameVersion = edition,
                    },
                },
            },
        };

    private static TaskConditionNodeDto CreateItemNode(
        string taskId,
        string objectiveId,
        string conditionId,
        string taskType,
        string itemTpl,
        int quantity)
        => new(
            ObjectiveId: objectiveId,
            ConditionId: conditionId,
            RootConditionId: conditionId,
            TaskId: taskId,
            Map: new MapRefDto("any", "Any Location", MapSource.RuleBased),
            TaskType: taskType,
            TargetTaskId: null,
            ConditionText: $"{taskType} {quantity}x {itemTpl}",
            RequiredCount: quantity,
            RequiredItems:
            [
                new TaskItemRequirementDto(
                    TargetItemTpls: [itemTpl],
                    TargetItemLabels: [itemTpl],
                    Quantity: quantity,
                    FoundInRaid: true,
                    TargetMatch: "Exact"),
            ],
            CompletionState: "Unknown",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

    private static TaskBranchDto CreateTreeTask(string taskId, IReadOnlyList<TaskConditionNodeDto> objectives)
        => new(
            TaskId: taskId,
            TaskName: taskId,
            Title: "Car Repair",
            TraderId: PraporId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteTaskIds: [],
            StartRequirements: [],
            StartingItems: [],
            Rewards: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderTasks: [],
            Objectives: objectives,
            FailConditions: [],
            FailRules: []);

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
                CultistRecipes = [],
            },
            Settings = null!,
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

    private static TaskIndexResponseDto CreateEmptyIndex(string version)
        => new(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskIndexStatsDto(0, 0, 0),
            Tasks: []);

    private static TaskTreeIndexResponseDto CreateEmptyTree(string version)
        => new(
            ApiVersion: "1.1.0",
            IndexVersion: version,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new TaskTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);

    private static JsonUtil CreateJsonUtil()
        => new([new SptJsonConverterRegistrator()]);

    private static DefaultHttpContext CreateGetContext(IServiceProvider services, string? queryString = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }
}
