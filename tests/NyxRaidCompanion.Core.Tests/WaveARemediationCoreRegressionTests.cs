using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using NyxRaidCompanion.DataAudit;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class WaveARemediationCoreRegressionTests
{
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string SparkPlugTpl = "590a3c0a86f774385a33c450";

    [Fact]
    public void CarRepairDisjointFindAndHandoverObjectivesPairByItemTplWithoutCrossWiring()
    {
        const string taskId = "59675d6c86f7740a842fc482";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-car-repair",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: taskId,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-batteries",
                            ConditionId: "cond-find-batteries",
                            TaskType: "FindItem",
                            RequiredCount: 4,
                            TargetItemTpls: [CarBatteryTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-plugs",
                            ConditionId: "cond-find-plugs",
                            TaskType: "FindItem",
                            RequiredCount: 8,
                            TargetItemTpls: [SparkPlugTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-batteries",
                            ConditionId: "cond-hand-batteries",
                            TaskType: "HandoverItem",
                            RequiredCount: 4,
                            TargetItemTpls: [CarBatteryTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-plugs",
                            ConditionId: "cond-hand-plugs",
                            TaskType: "HandoverItem",
                            RequiredCount: 8,
                            TargetItemTpls: [SparkPlugTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 4);

        var response = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-v1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 20,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = ["cond-find-batteries", "cond-hand-batteries"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(response.Tasks).Objectives;
        Assert.Equal(4, objectives.Count);

        // [0] Find 4 Batteries stays Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Null(objectives[0].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);

        // [1] Find 8 Spark Plugs stays InProgress (0/8), NOT cross-wired to Hand in 4 Batteries
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Null(objectives[1].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[1].Quantity);

        // [2] Hand in 4 Batteries is Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[2].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[2].Quantity);

        // [3] Hand in 8 Spark Plugs is InProgress (0/8)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[3].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), objectives[3].Quantity);

        // Even if only Hand in 4 Batteries is marked complete in profile conditions,
        // it promotes Find 4 Batteries (4/4) without touching Find 8 Spark Plugs (0/8).
        var handoverOnlyResponse = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-v2",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 20,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [taskId] = ["cond-hand-batteries"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var handoverOnlyObjectives = Assert.Single(handoverOnlyResponse.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, handoverOnlyObjectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), handoverOnlyObjectives[0].Quantity);
        Assert.Equal(ObjectiveProgressState.InProgress, handoverOnlyObjectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 8), handoverOnlyObjectives[1].Quantity);
    }

    [Fact]
    public void ConditionFlattenerPreservesRequiredCountsForExitStatusShotsArenaPlacementAndSellItemToTrader()
    {
        using var doc = JsonDocument.Parse("""
            [
              {
                "id": "cond-sales-night",
                "conditionType": "CounterCreator",
                "value": 7,
                "counter": {
                  "id": "counter-sales-night",
                  "conditions": [
                    { "id": "c-loc", "conditionType": "Location", "target": ["Interchange"] },
                    { "id": "c-exit", "conditionType": "ExitStatus", "status": ["Survived", "RunThrough"] }
                  ]
                }
              },
              {
                "id": "cond-shots-counter",
                "conditionType": "CounterCreator",
                "value": 3,
                "counter": {
                  "id": "counter-shots",
                  "conditions": [
                    { "id": "c-shots", "conditionType": "Shots", "target": "Savage", "bodyPart": ["LeftLeg", "RightLeg"] }
                  ]
                }
              },
              {
                "id": "cond-arena-place",
                "conditionType": "CounterCreator",
                "value": 4,
                "counter": {
                  "id": "counter-arena",
                  "conditions": [
                    { "id": "c-arena-mode", "conditionType": "ArenaGameMode", "target": ["TeamFight"] },
                    { "id": "c-arena-place", "conditionType": "ArenaMatchPlace", "compareMethod": "<=", "value": 3 }
                  ]
                }
              },
              {
                "id": "cond-circulate",
                "conditionType": "SellItemToTrader",
                "target": ["54009119af1c881c07000029"],
                "trader": "5ac3b934156ae10c4430e83c",
                "value": 250
              }
            ]
            """);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives(doc.RootElement.EnumerateArray().ToList(), unknown);

        Assert.Empty(unknown);
        Assert.Equal(4, objectives.Count);

        var salesNightLeaf = Assert.Single(objectives[0].Leaves);
        Assert.Equal("ExitStatus", salesNightLeaf.ConditionType);
        Assert.Equal(7, salesNightLeaf.RequiredCount);

        var shotsLeaf = Assert.Single(objectives[1].Leaves);
        Assert.Equal("Shots", shotsLeaf.ConditionType);
        Assert.Equal(3, shotsLeaf.RequiredCount);

        var arenaLeaf = Assert.Single(objectives[2].Leaves);
        Assert.Equal(4, arenaLeaf.RequiredCount);

        var circulateLeaf = Assert.Single(objectives[3].Leaves);
        Assert.Equal("SellItemToTrader", circulateLeaf.ConditionType);
        Assert.Equal(250, circulateLeaf.RequiredCount);

        // Verify TaskStatusDeriver derives 3/7 progress for Sales Night from condition counter 3.
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-sales-night",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: "5ae4499a86f77449783815db",
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: salesNightLeaf.ObjectiveId,
                            ConditionId: salesNightLeaf.ConditionId,
                            TaskType: salesNightLeaf.ConditionType,
                            RequiredCount: salesNightLeaf.RequiredCount ?? 0),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 1);

        var derived = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-sales-night",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 32,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["5ae4499a86f77449783815db"] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["cond-sales-night"] = 3,
            });

        var salesNightStatus = Assert.Single(Assert.Single(derived.Tasks).Objectives);
        Assert.Equal(ObjectiveProgressState.InProgress, salesNightStatus.State);
        Assert.Equal(new TaskStatusObjectiveProgressDto(3, 7, 42), salesNightStatus.Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(3, 7), salesNightStatus.Quantity);
    }

    [Fact]
    public void LaunchFlareWithZoneTargetDoesNotEmitFakeRequiredItems()
    {
        using var doc = JsonDocument.Parse("""
            [
              {
                "id": "payback-flare-standalone",
                "conditionType": "LaunchFlare",
                "target": "quest_zone_keeper4_flare"
              },
              {
                "id": "payback-flare-counter",
                "conditionType": "CounterCreator",
                "value": 1,
                "counter": {
                  "id": "counter-flare",
                  "conditions": [
                    {
                      "id": "child-flare",
                      "conditionType": "LaunchFlare",
                      "target": ["quest_zone_keeper4_flare"]
                    }
                  ]
                }
              }
            ]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(2, objectives.Count);
        var standaloneFlare = Assert.Single(objectives[0].Leaves);
        Assert.Equal("LaunchFlare", standaloneFlare.ConditionType);
        Assert.Null(standaloneFlare.RequiredItems);

        var counterFlare = Assert.Single(objectives[1].Leaves);
        Assert.Equal("LaunchFlare", counterFlare.ConditionType);
        Assert.Null(counterFlare.RequiredItems);
    }

    [Fact]
    public void InnerResetOnSessionEndAndBodyPartsHealthEffectsPopulateRaidConstraints()
    {
        using var doc = JsonDocument.Parse("""
            [
              {
                "id": "tough-guy-kills",
                "conditionType": "CounterCreator",
                "value": 3,
                "oneSessionOnly": false,
                "counter": {
                  "id": "tough-guy-counter",
                  "conditions": [
                    {
                      "id": "child-loc",
                      "conditionType": "Location",
                      "target": ["Woods"]
                    },
                    {
                      "id": "child-kills",
                      "conditionType": "Kills",
                      "target": "Savage",
                      "resetOnSessionEnd": true
                    }
                  ]
                }
              },
              {
                "id": "zhivchik-dehydration",
                "conditionType": "CounterCreator",
                "value": 1,
                "counter": {
                  "id": "zhivchik-counter",
                  "conditions": [
                    {
                      "id": "child-health",
                      "conditionType": "HealthEffect",
                      "time": { "compareMethod": ">=", "value": 300 },
                      "bodyPartsWithEffects": [
                        {
                          "bodyParts": ["Chest", "Stomach"],
                          "effects": ["Dehydration"]
                        }
                      ]
                    }
                  ]
                }
              }
            ]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(2, objectives.Count);

        var toughGuyLeaf = Assert.Single(objectives[0].Leaves);
        Assert.NotNull(toughGuyLeaf.RaidConstraints);
        Assert.True(toughGuyLeaf.RaidConstraints!.OneSessionOnly);

        var zhivchikLeaf = Assert.Single(objectives[1].Leaves);
        Assert.NotNull(zhivchikLeaf.RaidConstraints);
        var healthEffects = zhivchikLeaf.RaidConstraints!.HealthEffects;
        Assert.NotNull(healthEffects);
        var effectEntry = Assert.Single(healthEffects!);
        Assert.Equal(
            "Dehydration",
            effectEntry.GetProperty("effects")[0].GetString());
        Assert.Equal(">=", effectEntry.GetProperty("time").GetProperty("compareMethod").GetString());
        Assert.Equal(300d, effectEntry.GetProperty("time").GetProperty("value").GetDouble());
    }

    [Fact]
    public void TaskDatabaseAuditAnalyzerTreatsQuestAndStandingResetRewardsAsKnownAndCountsUnknownConditionsOnce()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"nrc-wave-a-audit-{Guid.NewGuid():N}");
        try
        {
            var dbRoot = Path.Combine(tempRoot, "database");
            Directory.CreateDirectory(Path.Combine(dbRoot, "templates"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "locales", "global"));

            File.WriteAllText(Path.Combine(dbRoot, "templates", "items.json"), "{}");
            File.WriteAllText(Path.Combine(dbRoot, "locales", "global", "en.json"), "{}");
            File.WriteAllText(Path.Combine(dbRoot, "templates", "quests.json"), """
                {
                  "q-audit-check": {
                    "_id": "q-audit-check",
                    "QuestName": "Audit Check",
                    "location": "56f40101d2720b2a4d8b45d6",
                    "rewards": {
                      "Started": [
                        { "type": "Quest", "target": "q-unlocked" }
                      ],
                      "Success": [
                        { "type": "TraderStandingReset", "target": "54cb50c76803fa8b248b4571", "value": 0.0 }
                      ]
                    },
                    "conditions": {
                      "AvailableForFinish": [
                        {
                          "id": "cond-unknown-root",
                          "conditionType": "WaveAUnknownRootCondition",
                          "value": 1
                        },
                        {
                          "id": "cond-counter",
                          "conditionType": "CounterCreator",
                          "value": 2,
                          "counter": {
                            "id": "counter-inner",
                            "conditions": [
                              {
                                "id": "cond-unknown-child",
                                "conditionType": "WaveAUnknownCounterChildCondition",
                                "value": 1
                              }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
                """);

            var result = TaskDatabaseAuditAnalyzer.Analyze(dbRoot);

            Assert.Empty(result.Report.UnknownRewardTypes);
            Assert.False(result.Report.UnknownRewardTypes.ContainsKey("Quest"));
            Assert.False(result.Report.UnknownRewardTypes.ContainsKey("TraderStandingReset"));

            Assert.Equal(2, result.Report.UnknownConditionTypes.Count);
            Assert.Equal(1, result.Report.UnknownConditionTypes["WaveAUnknownRootCondition"]);
            Assert.Equal(1, result.Report.UnknownConditionTypes["WaveAUnknownCounterChildCondition"]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
