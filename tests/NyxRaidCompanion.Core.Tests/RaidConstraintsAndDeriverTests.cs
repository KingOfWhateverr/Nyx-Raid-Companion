using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Status;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Core.Tests;

public sealed class RaidConstraintsAndDeriverTests
{
    [Fact]
    public void StandaloneKillsExtractsAllRaidConstraintsAndDeduplicatesEntries()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "kill-constraints",
              "conditionType": "Kills",
              "target": "Savage",
              "value": 10,
              "daytime": { "from": 22, "to": 5 },
              "weapon": ["tpl-ak", "TPL-AK", "  tpl-m4  ", " "],
              "weaponModsInclusive": [["mod-a", "MOD-A"], ["mod-b", "mod-c"], ["mod-a"]],
              "equipmentInclusive": [["helmet-a"], ["vest-a", "vest-b"], ["vest-a", "vest-b"]],
              "distance": { "compareMethod": ">=", "value": 100 }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        var constraints = leaf.RaidConstraints;
        Assert.NotNull(constraints);
        Assert.Equal(22, constraints!.DaytimeFrom);
        Assert.Equal(5, constraints.DaytimeTo);
        Assert.Equal(["tpl-ak", "tpl-m4"], constraints.WeaponTpls);
        Assert.NotNull(constraints.WeaponModGroups);
        Assert.Equal(2, constraints.WeaponModGroups!.Count);
        Assert.Equal(["mod-a"], constraints.WeaponModGroups[0]);
        Assert.Equal(["mod-b", "mod-c"], constraints.WeaponModGroups[1]);
        Assert.NotNull(constraints.EquipmentGroups);
        Assert.Equal(2, constraints.EquipmentGroups!.Count);
        Assert.Equal(["helmet-a"], constraints.EquipmentGroups[0]);
        Assert.Equal(["vest-a", "vest-b"], constraints.EquipmentGroups[1]);
        Assert.Equal(new TaskNumericComparisonDto(">=", 100), constraints.Distance);
    }

    [Fact]
    public void StandaloneKillsIgnoresZeroDaytimeAndZeroDistanceWithoutSpuriousEmission()
    {
        using var zeroOnlyDoc = JsonDocument.Parse("""
            [{
              "id": "kill-zero-only",
              "conditionType": "Kills",
              "target": "Savage",
              "value": 3,
              "daytime": { "from": 0, "to": 0 },
              "distance": { "compareMethod": ">=", "value": 0 }
            }]
            """);

        var zeroOnlyObjectives = ConditionFlattener.BuildObjectives(
            zeroOnlyDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var zeroOnlyLeaf = Assert.Single(Assert.Single(zeroOnlyObjectives).Leaves);
        Assert.Null(zeroOnlyLeaf.RaidConstraints);

        using var mixedDoc = JsonDocument.Parse("""
            [{
              "id": "kill-zero-plus-weapon",
              "conditionType": "Kills",
              "target": "Savage",
              "value": 3,
              "daytime": { "from": 0, "to": 0 },
              "distance": { "compareMethod": "<=", "value": 0 },
              "weapon": ["tpl-mosin"]
            }]
            """);

        var mixedObjectives = ConditionFlattener.BuildObjectives(
            mixedDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var mixedLeaf = Assert.Single(Assert.Single(mixedObjectives).Leaves);
        Assert.NotNull(mixedLeaf.RaidConstraints);
        Assert.Null(mixedLeaf.RaidConstraints!.DaytimeFrom);
        Assert.Null(mixedLeaf.RaidConstraints.DaytimeTo);
        Assert.Null(mixedLeaf.RaidConstraints.Distance);
        Assert.Equal(["tpl-mosin"], mixedLeaf.RaidConstraints.WeaponTpls);

        using var halfZeroDaytimeDoc = JsonDocument.Parse("""
            [{
              "id": "kill-midnight-window",
              "conditionType": "Kills",
              "target": "Savage",
              "value": 3,
              "daytime": { "from": 0, "to": 6 }
            }]
            """);

        var halfZeroObjectives = ConditionFlattener.BuildObjectives(
            halfZeroDaytimeDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var halfZeroLeaf = Assert.Single(Assert.Single(halfZeroObjectives).Leaves);
        Assert.NotNull(halfZeroLeaf.RaidConstraints);
        Assert.Equal(0, halfZeroLeaf.RaidConstraints!.DaytimeFrom);
        Assert.Equal(6, halfZeroLeaf.RaidConstraints.DaytimeTo);
    }

    [Fact]
    public void StandaloneNonCombatLeafDoesNotEmitRaidConstraints()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "visit-place",
              "conditionType": "VisitPlace",
              "target": "zone_1",
              "daytime": { "from": 22, "to": 5 },
              "weapon": ["tpl-ak"],
              "distance": { "compareMethod": ">=", "value": 50 }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Null(leaf.RaidConstraints);
    }

    [Fact]
    public void CounterCreatorMergesRaidConstraintsAcrossChildrenAndSuppressesZeros()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "counter-root",
              "conditionType": "CounterCreator",
              "value": 5,
              "counter": {
                "id": "counter-root",
                "conditions": [
                  {
                    "id": "child-equip",
                    "conditionType": "Equipment",
                    "daytime": { "from": 0, "to": 0 },
                    "distance": { "compareMethod": "<=", "value": 0 },
                    "equipmentInclusive": [["ushanka"], ["scav-vest"]]
                  },
                  {
                    "id": "child-kills",
                    "conditionType": "Kills",
                    "target": "Savage",
                    "savageRole": ["Savage"],
                    "daytime": { "from": 23, "to": 5 },
                    "weapon": ["shotgun-tpl", "SHOTGUN-TPL"],
                    "weaponModsInclusive": [["suppressor-tpl"], ["sight-tpl"]],
                    "equipmentInclusive": [["ushanka"]],
                    "distance": { "compareMethod": ">=", "value": 45 }
                  },
                  {
                    "id": "child-loc",
                    "conditionType": "Location",
                    "target": ["bigmap"]
                  }
                ]
              }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal("Kills", leaf.ConditionType);
        Assert.Equal(5, leaf.RequiredCount);
        Assert.Equal("bigmap", leaf.LocationId);

        var constraints = leaf.RaidConstraints;
        Assert.NotNull(constraints);
        Assert.Equal(23, constraints!.DaytimeFrom);
        Assert.Equal(5, constraints.DaytimeTo);
        Assert.Equal(["shotgun-tpl"], constraints.WeaponTpls);
        Assert.NotNull(constraints.WeaponModGroups);
        Assert.Equal(2, constraints.WeaponModGroups!.Count);
        Assert.Equal(["suppressor-tpl"], constraints.WeaponModGroups[0]);
        Assert.Equal(["sight-tpl"], constraints.WeaponModGroups[1]);
        Assert.NotNull(constraints.EquipmentGroups);
        Assert.Equal(2, constraints.EquipmentGroups!.Count);
        Assert.Equal(["ushanka"], constraints.EquipmentGroups[0]);
        Assert.Equal(["scav-vest", "ushanka"], constraints.EquipmentGroups[1]);
        Assert.Equal(new TaskNumericComparisonDto(">=", 45), constraints.Distance);
    }

    [Fact]
    public void StandaloneExtractsExclusiveGroupsAndSerializesWithoutNullNoise()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "kill-exclusive",
              "conditionType": "Kills",
              "target": "Savage",
              "value": 5,
              "weaponModsExclusive": [["scope-a", "SCOPE-A", " "], ["scope-b", "scope-c"], ["scope-b", "scope-c"]],
              "equipmentExclusive": [["armor-a", " ARMOR-A ", ""], ["helmet-a", "visor-a"], ["HELMET-A", "  visor-a  "]]
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        var constraints = leaf.RaidConstraints;
        Assert.NotNull(constraints);
        Assert.Null(constraints!.WeaponModGroups);
        Assert.Null(constraints.EquipmentGroups);
        Assert.NotNull(constraints.WeaponModExclusiveGroups);
        Assert.Equal(2, constraints.WeaponModExclusiveGroups!.Count);
        Assert.Equal(["scope-a"], constraints.WeaponModExclusiveGroups[0]);
        Assert.Equal(["scope-b", "scope-c"], constraints.WeaponModExclusiveGroups[1]);
        Assert.NotNull(constraints.EquipmentExclusiveGroups);
        Assert.Equal(2, constraints.EquipmentExclusiveGroups!.Count);
        Assert.Equal(["armor-a"], constraints.EquipmentExclusiveGroups[0]);
        Assert.Equal(["helmet-a", "visor-a"], constraints.EquipmentExclusiveGroups[1]);

        var serialized = JsonSerializer.Serialize(constraints);
        Assert.Contains("\"weaponModExclusiveGroups\"", serialized, StringComparison.Ordinal);
        Assert.Contains("\"equipmentExclusiveGroups\"", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("\"weaponModExclusiveGroupLabels\"", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("\"equipmentExclusiveGroupLabels\"", serialized, StringComparison.Ordinal);
    }

    [Fact]
    public void StandaloneEquipmentAndShotsExtractInclusiveAndExclusiveGroups()
    {
        using var doc = JsonDocument.Parse("""
            [
              {
                "id": "standalone-equip",
                "conditionType": "Equipment",
                "equipmentInclusive": [["ushanka", "USHANKA"], ["scav-vest"]],
                "equipmentExclusive": [["ban-armor", "  BAN-ARMOR  "], ["ban-armor"]]
              },
              {
                "id": "standalone-shots",
                "conditionType": "Shots",
                "target": "Savage",
                "value": 10,
                "weaponModsInclusive": [["suppressor"]],
                "weaponModsExclusive": [["thermal", "THERMAL"], ["thermal"]]
              }
            ]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(2, objectives.Count);

        var equipConstraints = Assert.Single(objectives[0].Leaves).RaidConstraints;
        Assert.NotNull(equipConstraints);
        Assert.Equal(2, equipConstraints!.EquipmentGroups!.Count);
        Assert.Equal(["ushanka"], equipConstraints.EquipmentGroups[0]);
        Assert.Equal(["scav-vest"], equipConstraints.EquipmentGroups[1]);
        var equipExclusive = Assert.Single(equipConstraints.EquipmentExclusiveGroups!);
        Assert.Equal(["ban-armor"], equipExclusive);

        var shotsConstraints = Assert.Single(objectives[1].Leaves).RaidConstraints;
        Assert.NotNull(shotsConstraints);
        Assert.Equal([["suppressor"]], shotsConstraints!.WeaponModGroups);
        Assert.Equal([["thermal"]], shotsConstraints.WeaponModExclusiveGroups);
    }

    [Fact]
    public void CounterCreatorPreservesSingleEquipmentChildGroupsUnchanged()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "counter-single-equip",
              "conditionType": "CounterCreator",
              "value": 5,
              "counter": {
                "id": "counter-single-equip",
                "conditions": [
                  {
                    "id": "child-equip",
                    "conditionType": "Equipment",
                    "equipmentInclusive": [["ushanka"], ["scav-vest", "balaclava"]],
                    "equipmentExclusive": [["armor-a"]]
                  },
                  {
                    "id": "child-kills",
                    "conditionType": "Kills",
                    "target": "Savage",
                    "weaponModsInclusive": [["suppressor", "sight"], ["muzzle"]]
                  },
                  {
                    "id": "child-loc",
                    "conditionType": "Location",
                    "target": ["bigmap"]
                  }
                ]
              }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        var constraints = leaf.RaidConstraints;
        Assert.NotNull(constraints);
        Assert.NotNull(constraints!.EquipmentGroups);
        Assert.Equal(2, constraints.EquipmentGroups!.Count);
        Assert.Equal(["ushanka"], constraints.EquipmentGroups[0]);
        Assert.Equal(["scav-vest", "balaclava"], constraints.EquipmentGroups[1]);
        Assert.Equal([["armor-a"]], constraints.EquipmentExclusiveGroups);
        Assert.NotNull(constraints.WeaponModGroups);
        Assert.Equal(2, constraints.WeaponModGroups!.Count);
        Assert.Equal(["suppressor", "sight"], constraints.WeaponModGroups[0]);
        Assert.Equal(["muzzle"], constraints.WeaponModGroups[1]);
    }

    [Fact]
    public void CounterCreatorCombinesMultipleInclusiveChildrenViaCartesianProductAndUnionsExclusiveGroups()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "counter-multi-equip",
              "conditionType": "CounterCreator",
              "value": 10,
              "counter": {
                "id": "counter-multi-equip",
                "conditions": [
                  {
                    "id": "equip-vests",
                    "conditionType": "Equipment",
                    "equipmentInclusive": [["vest-a"], ["vest-b"]],
                    "equipmentExclusive": [["ban-armor"]]
                  },
                  {
                    "id": "equip-hats",
                    "conditionType": "Equipment",
                    "equipmentInclusive": [["hat-1"], ["hat-2"]],
                    "equipmentExclusive": [["ban-armor"], ["ban-helmet"]]
                  },
                  {
                    "id": "kills-1",
                    "conditionType": "Kills",
                    "target": "Pmc",
                    "weaponModsInclusive": [["suppressor", "grip"], ["muzzle"]],
                    "weaponModsExclusive": [["scope-1"]]
                  },
                  {
                    "id": "kills-2",
                    "conditionType": "Kills",
                    "target": "Pmc",
                    "weaponModsInclusive": [["GRIP", "laser"], ["suppressor"]],
                    "weaponModsExclusive": [["scope-1"], ["scope-2"]]
                  }
                ]
              }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var constraints = Assert.Single(Assert.Single(objectives).Leaves).RaidConstraints;
        Assert.NotNull(constraints);

        Assert.NotNull(constraints!.EquipmentGroups);
        Assert.Equal(4, constraints.EquipmentGroups!.Count);
        Assert.Equal(["vest-a", "hat-1"], constraints.EquipmentGroups[0]);
        Assert.Equal(["vest-a", "hat-2"], constraints.EquipmentGroups[1]);
        Assert.Equal(["vest-b", "hat-1"], constraints.EquipmentGroups[2]);
        Assert.Equal(["vest-b", "hat-2"], constraints.EquipmentGroups[3]);

        Assert.NotNull(constraints.WeaponModGroups);
        Assert.Equal(4, constraints.WeaponModGroups!.Count);
        Assert.Equal(["suppressor", "grip", "laser"], constraints.WeaponModGroups[0]);
        Assert.Equal(["suppressor", "grip"], constraints.WeaponModGroups[1]);
        Assert.Equal(["muzzle", "GRIP", "laser"], constraints.WeaponModGroups[2]);
        Assert.Equal(["muzzle", "suppressor"], constraints.WeaponModGroups[3]);

        // Order-insensitive outer group deduplication: (a OR b) AND (b OR a) -> (a AND b), (a), (b)
        using var symDoc = JsonDocument.Parse("""
            [{
              "id": "counter-sym",
              "conditionType": "CounterCreator",
              "value": 1,
              "counter": {
                "id": "counter-sym",
                "conditions": [
                  { "id": "c1", "conditionType": "Kills", "weaponModsInclusive": [["mod-a"], ["mod-b"]] },
                  { "id": "c2", "conditionType": "Kills", "weaponModsInclusive": [["MOD-B"], ["mod-a"]] }
                ]
              }
            }]
            """);
        var symConstraints = Assert.Single(Assert.Single(ConditionFlattener.BuildObjectives(
            symDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))).Leaves).RaidConstraints;
        Assert.NotNull(symConstraints?.WeaponModGroups);
        Assert.Equal(3, symConstraints!.WeaponModGroups!.Count);
        Assert.Equal(["mod-a", "MOD-B"], symConstraints.WeaponModGroups[0]);
        Assert.Equal(["mod-a"], symConstraints.WeaponModGroups[1]);
        Assert.Equal(["mod-b"], symConstraints.WeaponModGroups[2]);

        Assert.NotNull(constraints.EquipmentExclusiveGroups);
        Assert.Equal(2, constraints.EquipmentExclusiveGroups!.Count);
        Assert.Equal(["ban-armor"], constraints.EquipmentExclusiveGroups[0]);
        Assert.Equal(["ban-helmet"], constraints.EquipmentExclusiveGroups[1]);

        Assert.NotNull(constraints.WeaponModExclusiveGroups);
        Assert.Equal(2, constraints.WeaponModExclusiveGroups!.Count);
        Assert.Equal(["scope-1"], constraints.WeaponModExclusiveGroups[0]);
        Assert.Equal(["scope-2"], constraints.WeaponModExclusiveGroups[1]);
    }

    [Fact]
    public void CounterCreatorCartesianProductAllows256AndFallsBackAbove256()
    {
        static string BuildGroupsJson(string prefix, int count)
            => string.Join(",", Enumerable.Range(0, count).Select(i => $"[\"{prefix}-{i}\"]"));

        using var exactDoc = JsonDocument.Parse($$"""
            [{
              "id": "counter-256",
              "conditionType": "CounterCreator",
              "value": 1,
              "counter": {
                "id": "counter-256",
                "conditions": [
                  { "id": "c1", "conditionType": "Equipment", "equipmentInclusive": [{{BuildGroupsJson("a", 16)}}] },
                  { "id": "c2", "conditionType": "Equipment", "equipmentInclusive": [{{BuildGroupsJson("b", 16)}}] }
                ]
              }
            }]
            """);

        var exactConstraints = Assert.Single(Assert.Single(ConditionFlattener.BuildObjectives(
            exactDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))).Leaves).RaidConstraints;
        Assert.NotNull(exactConstraints?.EquipmentGroups);
        Assert.Equal(256, exactConstraints!.EquipmentGroups!.Count);
        Assert.Equal(["a-0", "b-0"], exactConstraints.EquipmentGroups[0]);
        Assert.Equal(["a-15", "b-15"], exactConstraints.EquipmentGroups[255]);

        using var overflowDoc = JsonDocument.Parse($$"""
            [{
              "id": "counter-272",
              "conditionType": "CounterCreator",
              "value": 1,
              "counter": {
                "id": "counter-272",
                "conditions": [
                  { "id": "c1", "conditionType": "Equipment", "equipmentInclusive": [{{BuildGroupsJson("a", 17)}}] },
                  { "id": "c2", "conditionType": "Equipment", "equipmentInclusive": [{{BuildGroupsJson("b", 16)}}] }
                ]
              }
            }]
            """);

        var overflowConstraints = Assert.Single(Assert.Single(ConditionFlattener.BuildObjectives(
            overflowDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))).Leaves).RaidConstraints;
        Assert.NotNull(overflowConstraints?.EquipmentGroups);
        Assert.Equal(33, overflowConstraints!.EquipmentGroups!.Count);
        Assert.Equal(["a-0"], overflowConstraints.EquipmentGroups[0]);
        Assert.Equal(["b-15"], overflowConstraints.EquipmentGroups[32]);

        using var overlapOverflowDoc = JsonDocument.Parse($$"""
            [{
              "id": "counter-overlap-overflow",
              "conditionType": "CounterCreator",
              "value": 1,
              "counter": {
                "id": "counter-overlap-overflow",
                "conditions": [
                  { "id": "c1", "conditionType": "Equipment", "equipmentInclusive": [["shared"], {{BuildGroupsJson("a", 16)}}] },
                  { "id": "c2", "conditionType": "Equipment", "equipmentInclusive": [["SHARED"], {{BuildGroupsJson("b", 15)}}] },
                  { "id": "c3", "conditionType": "Kills", "weaponModsInclusive": [{{BuildGroupsJson("m", 17)}}] },
                  { "id": "c4", "conditionType": "Kills", "weaponModsInclusive": [{{BuildGroupsJson("n", 16)}}] }
                ]
              }
            }]
            """);

        var overlapOverflow = Assert.Single(Assert.Single(ConditionFlattener.BuildObjectives(
            overlapOverflowDoc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase))).Leaves).RaidConstraints;
        Assert.NotNull(overlapOverflow?.EquipmentGroups);
        Assert.Equal(32, overlapOverflow!.EquipmentGroups!.Count);
        Assert.Single(overlapOverflow.EquipmentGroups, static g => g.Count == 1 && g[0].Equals("shared", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(overlapOverflow.WeaponModGroups);
        Assert.Equal(33, overlapOverflow.WeaponModGroups!.Count);
    }

    [Fact]
    public void CounterCreatorWithOnlyZeroDaytimeAndDistanceEmitsNullRaidConstraints()
    {
        using var doc = JsonDocument.Parse("""
            [{
              "id": "counter-zeros",
              "conditionType": "CounterCreator",
              "value": 4,
              "counter": {
                "id": "counter-zeros",
                "conditions": [
                  {
                    "id": "child-kills",
                    "conditionType": "Kills",
                    "target": "Savage",
                    "daytime": { "from": 0, "to": 0 },
                    "distance": { "compareMethod": ">=", "value": 0 }
                  },
                  {
                    "id": "child-loc",
                    "conditionType": "Location",
                    "target": ["woods"]
                  }
                ]
              }
            }]
            """);

        var objectives = ConditionFlattener.BuildObjectives(
            doc.RootElement.EnumerateArray().ToList(),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal("Kills", leaf.ConditionType);
        Assert.Null(leaf.RaidConstraints);
    }

    [Fact]
    public void CounterCreatorPreservesRaidFiltersAndItemObjectives()
    {
        using var doc = JsonDocument.Parse("""
            [
                {
                    "id":"raid", "conditionType":"CounterCreator", "value":2, "oneSessionOnly":true,
                    "counter":{"id":"counter","conditions":[
                        {"id":"kill","conditionType":"Kills","bodyPart":["Head"],"weaponCaliber":["Caliber545x39"],
                         "distance":{"compareMethod":">=","value":25},"healthEffect":["Pain"]},
                        {"id":"range","conditionType":"Shots","distance":{"compareMethod":"<","value":75},"buff":"Stim"},
                        {"id":"exit","conditionType":"ExitStatus","status":["Transit"]},
                        {"id":"flare","conditionType":"LaunchFlare","target":["flare-tpl"]}
                    ]}
                },
                {"id":"beacon","conditionType":"PlaceBeacon","target":"marker-tpl","plantTime":12.5},
                {"id":"use","conditionType":"UseItem","target":"med-tpl","value":3}
            ]
            """);
        var objectives = ConditionFlattener.BuildObjectives(doc.RootElement.EnumerateArray().ToArray(), new Dictionary<string, int>());
        var raid = Assert.Single(objectives[0].Leaves);
        var constraints = Assert.IsType<TaskRaidConstraintsDto>(raid.RaidConstraints);
        Assert.True(constraints.OneSessionOnly);
        Assert.Equal(["Head"], constraints.BodyParts);
        Assert.Equal(["Caliber545x39"], constraints.WeaponCalibers);
        Assert.Equal(["Pain", "Stim"], constraints.HealthEffects?.Select(static effect => effect.GetString()));
        Assert.Equal(new TaskNumericComparisonDto(">=", 25), constraints.DistanceMin);
        Assert.Equal(new TaskNumericComparisonDto("<", 75), constraints.DistanceMax);
        Assert.Equal(["Transit"], constraints.ExitStatuses);
        Assert.Equal("flare-tpl", Assert.Single(Assert.Single(raid.RequiredItems!).TargetItemTpls));
        Assert.Equal(12.5, Assert.Single(objectives[1].Leaves).RaidConstraints?.PlantTimeSeconds);
        var used = Assert.Single(Assert.Single(objectives[2].Leaves).RequiredItems!);
        Assert.Equal(["med-tpl"], used.TargetItemTpls);
        Assert.Equal(3, used.Quantity);
    }

    [Fact]
    public void DeriveUsesLiveValuesWithFractionalThresholdsAndHonorsExistingCounters()
    {
        var projection = new TaskStatusProjection("index", [
            new TaskStatusProjectionTask("task", [
                new TaskStatusProjectionObjective("standing", "standing", "TraderStanding", 0),
                new TaskStatusProjectionObjective("loyalty", "loyalty", "TraderLoyalty", 3),
                new TaskStatusProjectionObjective("hideout", "hideout", "HideoutArea", 2)
            ])
        ], 1, 3);

        var response = TaskStatusDeriver.Derive(
            projection, "api", "version", DateTimeOffset.UnixEpoch, "profile", "Nyx", "Usec", 10, [],
            new Dictionary<string, TaskStatus> { ["task"] = TaskStatus.Started },
            new Dictionary<string, IReadOnlyCollection<string>>(),
            new Dictionary<string, int> { ["loyalty"] = 0 },
            resolveLiveProgress: (_, condition) => condition switch
            {
                "standing" => TaskLiveProgress.Evaluate(0.25, 0.5, ">="),
                "loyalty" => TaskLiveProgress.Evaluate(3, 3, ">="),
                _ => TaskLiveProgress.Evaluate(2, 2, ">="),
            });

        var objectives = Assert.Single(response.Tasks).Objectives;
        Assert.Equal(new TaskStatusObjectiveProgressDto(0.25, 0.5, 50), objectives[0].Progress);
        Assert.Equal(new TaskStatusObjectiveProgressDto(0, 3, 0), objectives[1].Progress);
        Assert.Equal(ObjectiveProgressState.InProgress, objectives[1].State);
        Assert.Equal(ObjectiveProgressState.Complete, objectives[2].State);
    }

    [Fact]
    public void DeriveForwardsProfileExperienceAvailableAfterUnlockUnixAndRepeatableTasks()
    {
        var projection = new TaskStatusProjection(
            IndexVersion: "index-v1",
            Tasks:
            [
                new TaskStatusProjectionTask(
                    "q-delayed",
                    [new TaskStatusProjectionObjective("q-delayed.obj", "c-delayed", "VisitPlace", 0)]),
                new TaskStatusProjectionTask(
                    "q-started",
                    [new TaskStatusProjectionObjective("q-started.obj", "c-started", "Kills", 2)]),
                new TaskStatusProjectionTask(
                    "q-zero-delay",
                    [new TaskStatusProjectionObjective("q-zero.obj", "c-zero", "VisitPlace", 0)])
            ],
            TaskCount: 3,
            ObjectiveCount: 3);

        var repeatable = new RepeatableTaskDto(
            TaskId: "rep-daily-1",
            Category: "daily",
            TraderId: "54cb50c76803fa8b248b4571",
            TraderName: "Prapor",
            Title: "Eliminate Scavs",
            Status: TaskStatus.Started,
            EndTimeUnix: 1_700_100_000L,
            XpReward: 4500,
            Rewards: [new TaskRewardDto("Experience", "+4,500 XP", 4500)],
            Objectives:
            [
                new RepeatableTaskObjectiveDto(
                    ObjectiveId: "rep-daily-1:c1",
                    ConditionId: "c1",
                    ConditionType: "Kills",
                    Text: "Eliminate 5 Scavs",
                    Map: new MapRefDto("bigmap", "Customs", MapSource.LocationId),
                    RequiredCount: 5,
                    CurrentCount: 2,
                    State: ObjectiveProgressState.InProgress)
            ]);

        var result = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-v1",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 25,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["q-delayed"] = TaskStatus.AvailableAfter,
                ["q-started"] = TaskStatus.Started,
                ["q-zero-delay"] = TaskStatus.AvailableAfter
            },
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            profileExperience: 987_654L,
            availableAfterUnlockUnixByTaskId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["q-delayed"] = 1_700_005_000L,
                ["q-started"] = 1_700_009_000L,
                ["q-zero-delay"] = 0L
            },
            repeatableTasks: [repeatable]);

        Assert.Equal(987_654L, result.Profile.Experience);
        Assert.Equal(1_700_005_000L, result.Tasks.Single(q => q.TaskId == "q-delayed").AvailableAfterUnlockUnix);
        Assert.Null(result.Tasks.Single(q => q.TaskId == "q-started").AvailableAfterUnlockUnix);
        Assert.Null(result.Tasks.Single(q => q.TaskId == "q-zero-delay").AvailableAfterUnlockUnix);
        var forwardedRepeatable = Assert.Single(result.RepeatableTasks!);
        Assert.Equal(repeatable, forwardedRepeatable);

        var defaultResult = TaskStatusDeriver.Derive(
            projection: projection,
            apiVersion: "1.1.0",
            statusVersion: "status-default",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "Nyx",
            profileSide: "Usec",
            profileLevel: 25,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase),
            completedConditionIdsByTaskId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(0L, defaultResult.Profile.Experience);
        Assert.Null(defaultResult.RepeatableTasks);
        Assert.All(defaultResult.Tasks, q => Assert.Null(q.AvailableAfterUnlockUnix));
    }
}
