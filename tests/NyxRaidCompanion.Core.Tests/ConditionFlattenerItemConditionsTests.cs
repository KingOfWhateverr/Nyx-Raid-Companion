using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class ConditionFlattenerItemConditionsTests
{
    [Theory]
    [InlineData("CompletableItem")]
    [InlineData("HasItem")]
    [InlineData("LocationTrigger")]
    [InlineData("SearchAndDestroy")]
    [InlineData("PrestigeLevel")]
    public void SptFiveConditionsRetainTypeAndCount(string conditionType)
    {
        var root = JsonSerializer.SerializeToElement(new { id = "c1", conditionType, target = "5991b51486f77447b112d44f", value = 2 });
        var unknown = new Dictionary<string, int>();
        var leaf = Assert.Single(Assert.Single(ConditionFlattener.BuildObjectives([root], unknown)).Leaves);
        Assert.Equal(conditionType, leaf.ConditionType);
        Assert.Equal(2, leaf.RequiredCount);
        Assert.Empty(unknown);
        if (conditionType is "CompletableItem" or "HasItem")
            Assert.Equal(2, Assert.Single(leaf.RequiredItems!).Quantity);
    }

    [Fact]
    public void PlaceBeaconWithoutValueDefaultsCountToOneAndIgnoresPlantTime()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "c-beacon-default",
              "conditionType": "PlaceBeacon",
              "plantTime": 30,
              "zoneId": "fuel1",
              "target": ["5991b51486f77447b112d44f"]
            }
            """);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives([doc.RootElement], unknown);

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal(1, leaf.RequiredCount);
        var req = Assert.Single(leaf.RequiredItems!);
        Assert.Equal(1, req.Quantity);
        Assert.Equal(["5991b51486f77447b112d44f"], req.TargetItemTpls);
    }

    [Fact]
    public void PlaceBeaconWithExplicitValueUsesValueInsteadOfPlantTime()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "c-beacon-explicit",
              "conditionType": "PlaceBeacon",
              "plantTime": 25,
              "value": 3,
              "zoneId": "zone_markers",
              "target": ["5991b51486f77447b112d44f"]
            }
            """);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives([doc.RootElement], unknown);

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal(3, leaf.RequiredCount);
        var req = Assert.Single(leaf.RequiredItems!);
        Assert.Equal(3, req.Quantity);
    }

    [Theory]
    [InlineData("LeaveItemAtLocation")]
    [InlineData("PlaceItem")]
    [InlineData("LeaveItemAtLocationCondition")]
    public void LeaveAndPlaceItemConditionsExtractRequiredCountAndItemsWithoutReadingPlantTime(string conditionType)
    {
        var json = $$"""
            {
              "id": "c-plant",
              "conditionType": "{{conditionType}}",
              "plantTime": 15,
              "value": 2,
              "zoneId": "stash_spot",
              "target": ["5b4391a586f7745321235ab2"]
            }
            """;
        using var doc = JsonDocument.Parse(json);

        var unknown = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var objectives = ConditionFlattener.BuildObjectives([doc.RootElement], unknown);

        var leaf = Assert.Single(Assert.Single(objectives).Leaves);
        Assert.Equal(2, leaf.RequiredCount);
        var req = Assert.Single(leaf.RequiredItems!);
        Assert.Equal(2, req.Quantity);
        Assert.Equal(["5b4391a586f7745321235ab2"], req.TargetItemTpls);
        Assert.Equal("Exact", req.TargetMatch);
    }
}
