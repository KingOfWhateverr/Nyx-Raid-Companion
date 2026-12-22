using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class CounterCreatorConstraintsTests
{
    private const string RespiratorTpl = "5aa7e276e5b5b000171d0647";
    private const string MarkerTpl = "5991b51486f77447b112d44f";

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
