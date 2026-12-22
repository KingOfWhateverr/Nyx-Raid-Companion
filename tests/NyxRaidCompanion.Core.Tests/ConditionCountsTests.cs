using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class ConditionCountsTests
{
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
}
