using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class Wave2CoreRegressionTests
{
    private const string RespiratorTpl = "5aa7e276e5b5b000171d0647";
    private const string MedicalBloodsetTpl = "5b4335ba86f7744d2837a264";
    private const string CmsKitTpl = "5d02778e86f774203e7dedbe";
    private const string DefibrillatorTpl = "5c052e6986f7746b207bc3c9";
    private const string MarkerTpl = "5991b51486f77447b112d44f";

    [Fact]
    public void VitaminsPart2LeadingHandoverObjectivesPairForwardByMatchingItemTplWithoutCrossWiring()
    {
        const string vitaminsPart2Id = "5c112d7e86f7740d6f647486";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-vitamins-p2",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: vitaminsPart2Id,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-respirator",
                            ConditionId: "cond-hand-respirator",
                            TaskType: "HandoverItem",
                            RequiredCount: 4,
                            TargetItemTpls: [RespiratorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-bloodset",
                            ConditionId: "cond-hand-bloodset",
                            TaskType: "HandoverItem",
                            RequiredCount: 3,
                            TargetItemTpls: [MedicalBloodsetTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-respirator",
                            ConditionId: "cond-find-respirator",
                            TaskType: "FindItem",
                            RequiredCount: 4,
                            TargetItemTpls: [RespiratorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-bloodset",
                            ConditionId: "cond-find-bloodset",
                            TaskType: "FindItem",
                            RequiredCount: 3,
                            TargetItemTpls: [MedicalBloodsetTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 4);

        var derived = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-vitamins-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 24,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [vitaminsPart2Id] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [vitaminsPart2Id] = ["cond-hand-respirator"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var objectives = Assert.Single(derived.Tasks).Objectives;
        Assert.Equal(4, objectives.Count);

        // [0] Handover 4 Respirators is Complete (4/4)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[0].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[0].Quantity);

        // [1] Handover 3 Medical Bloodsets remains InProgress (0/3)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 3), objectives[1].Quantity);

        // [2] Forward FindItem 4 Respirators pairs with [0] HandoverItem via RespiratorTpl -> Complete (4/4, Progress = null)
        Assert.Equal(ObjectiveProgressState.Complete, objectives[2].State);
        Assert.Null(objectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(4, 4), objectives[2].Quantity);

        // [3] Forward FindItem 3 Medical Bloodsets pairs with [1] HandoverItem -> InProgress (0/3, Progress = null)
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[3].State);
        Assert.Null(objectives[3].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 3), objectives[3].Quantity);
    }

    [Fact]
    public void AmbulanceLeadingUnpairedHandoverDoesNotStealForwardFindItemForDifferentTpl()
    {
        const string ambulanceId = "5d25e2c386f77443e7549029";
        var projection = new TaskStatusProjection(
            IndexVersion: "idx-ambulance",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    TaskId: ambulanceId,
                    Objectives:
                    [
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-cms",
                            ConditionId: "cond-hand-cms",
                            TaskType: "HandoverItem",
                            RequiredCount: 2,
                            TargetItemTpls: [CmsKitTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-hand-defib",
                            ConditionId: "cond-hand-defib",
                            TaskType: "HandoverItem",
                            RequiredCount: 1,
                            TargetItemTpls: [DefibrillatorTpl]),
                        new TaskStatusProjectionObjective(
                            ObjectiveId: "obj-find-defib",
                            ConditionId: "cond-find-defib",
                            TaskType: "FindItem",
                            RequiredCount: 1,
                            TargetItemTpls: [DefibrillatorTpl]),
                    ]),
            ],
            TaskCount: 1,
            ObjectiveCount: 3);

        // Completing only Handover CMS kits (index 0) must NOT mark Find Defibrillator (index 2) Complete.
        var afterCmsOnly = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-ambulance-1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 30,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = ["cond-hand-cms"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var cmsOnlyObjectives = Assert.Single(afterCmsOnly.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, cmsOnlyObjectives[0].State);
        Assert.Equal(ObjectiveProgressState.InProgress, cmsOnlyObjectives[1].State);
        Assert.Equal(ObjectiveProgressState.InProgress, cmsOnlyObjectives[2].State);
        Assert.Null(cmsOnlyObjectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(0, 1), cmsOnlyObjectives[2].Quantity);

        // Completing Handover Defibrillator (index 1) promotes forward Find Defibrillator (index 2) to Complete.
        var afterDefibHandover = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-ambulance-2",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "pmc-1",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 30,
            traderInfos: [],
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = TaskStatus.Started,
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [ambulanceId] = ["cond-hand-cms", "cond-hand-defib"],
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var defibObjectives = Assert.Single(afterDefibHandover.Tasks).Objectives;
        Assert.Equal(ObjectiveProgressState.Complete, defibObjectives[2].State);
        Assert.Null(defibObjectives[2].Progress);
        Assert.Equal(new TaskStatusObjectiveQuantityDto(1, 1), defibObjectives[2].Quantity);
    }

    [Theory]
    [InlineData("ExitStatus", """{ "id": "c-spatial", "conditionType": "ExitStatus", "status": ["Survived"] }""")]
    [InlineData("VisitPlace", """{ "id": "c-spatial", "conditionType": "VisitPlace", "target": "zone_dorms_safe" }""")]
    [InlineData("InZone", """{ "id": "c-spatial", "conditionType": "InZone", "zoneIds": ["zone_fortress"] }""")]
    [InlineData("LaunchFlare", """{ "id": "c-spatial", "conditionType": "LaunchFlare", "target": "zone_flare_area" }""")]
    [InlineData("PlaceItem", $$"""{ "id": "c-spatial", "conditionType": "PlaceItem", "target": ["{{MarkerTpl}}"], "zoneId": "zone_mark_truck", "plantTime": 20 }""")]
    public void CounterCreatorWithLeadingEquipmentChildResolvesPrimaryConditionTypeToSpatialGameplayChild(
        string expectedConditionType,
        string spatialChildJson)
    {
        using var doc = JsonDocument.Parse($$"""
            [
              {
                "id": "cond-dressed-spatial",
                "conditionType": "CounterCreator",
                "value": 1,
                "counter": {
                  "id": "counter-dressed-spatial",
                  "conditions": [
                    {
                      "id": "c-equip",
                      "conditionType": "Equipment",
                      "equipmentInclusive": [["{{RespiratorTpl}}"]]
                    },
                    {
                      "id": "c-loc",
                      "conditionType": "Location",
                      "target": ["bigmap"]
                    },
                    {{spatialChildJson}}
                  ]
                }
              }
            ]
            """);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives(doc.RootElement.EnumerateArray().ToList(), unknown);

        Assert.Empty(unknown);
        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal(expectedConditionType, leaf.ConditionType);
        Assert.NotEqual("Equipment", leaf.ConditionType);
        Assert.Equal("bigmap", leaf.LocationId);

        // Leading Equipment child still contributes its gear constraints to RaidConstraints.
        Assert.NotNull(leaf.RaidConstraints);
        var equipGroup = Assert.Single(leaf.RaidConstraints!.EquipmentGroups!);
        Assert.Equal([RespiratorTpl], equipGroup);
    }

    [Fact]
    public void HealthBuffConditionExtractsStringAndStringArrayTargetsIntoRaidConstraintsHealthEffects()
    {
        using var doc = JsonDocument.Parse("""
            [
              {
                "id": "cond-obdolbos-standalone-scalar",
                "conditionType": "HealthBuff",
                "target": "Buffs_Obdolbos"
              },
              {
                "id": "cond-obdolbos-standalone-array",
                "conditionType": "HealthBuff",
                "target": ["Buffs_Obdolbos", "Buffs_SJ6TGLabs"]
              },
              {
                "id": "cond-obdolbos-counter",
                "conditionType": "CounterCreator",
                "value": 5,
                "counter": {
                  "id": "counter-obdolbos",
                  "conditions": [
                    {
                      "id": "child-buff-scalar",
                      "conditionType": "HealthBuff",
                      "target": "Buffs_Obdolbos"
                    },
                    {
                      "id": "child-buff-array",
                      "conditionType": "HealthBuff",
                      "target": ["Buffs_Obdolbos", "Buffs_MULE"]
                    },
                    {
                      "id": "child-kills",
                      "conditionType": "Kills",
                      "target": "Savage"
                    }
                  ]
                }
              }
            ]
            """);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives(doc.RootElement.EnumerateArray().ToList(), unknown);

        Assert.Empty(unknown);
        Assert.Equal(3, objectives.Count);

        var scalarLeaf = Assert.Single(objectives[0].Leaves);
        Assert.Equal("HealthBuff", scalarLeaf.ConditionType);
        Assert.NotNull(scalarLeaf.RaidConstraints?.HealthEffects);
        Assert.Equal(
            ["Buffs_Obdolbos"],
            scalarLeaf.RaidConstraints!.HealthEffects!.Select(static e => e.GetString()));

        var arrayLeaf = Assert.Single(objectives[1].Leaves);
        Assert.Equal("HealthBuff", arrayLeaf.ConditionType);
        Assert.NotNull(arrayLeaf.RaidConstraints?.HealthEffects);
        Assert.Equal(
            ["Buffs_Obdolbos", "Buffs_SJ6TGLabs"],
            arrayLeaf.RaidConstraints!.HealthEffects!.Select(static e => e.GetString()));

        var counterLeaf = Assert.Single(objectives[2].Leaves);
        Assert.Equal("Kills", counterLeaf.ConditionType);
        Assert.NotNull(counterLeaf.RaidConstraints?.HealthEffects);
        Assert.Equal(
            ["Buffs_Obdolbos", "Buffs_MULE"],
            counterLeaf.RaidConstraints!.HealthEffects!.Select(static e => e.GetString()));
    }
}
