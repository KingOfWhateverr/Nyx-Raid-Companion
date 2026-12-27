using System.Globalization;
using NyxRaidCompanion.Server.Util;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class InventoryLocationTests
{
    [Fact]
    public void NestedItemsInheritTheirRootAndEquipmentSlot()
    {
        var roots = new
        {
            Stash = "stash",
            SortingTable = "sort",
            Equipment = "gear",
            QuestRaidItems = "raid",
            QuestStashItems = "quest",
            HideoutAreaStashes = new Dictionary<string, string> { ["area"] = "hideout" }
        };
        static object Row(string id, string parent, string? slot = null) => new { Id = id, ParentId = parent, SlotId = slot };
        var inventory = PmcProfileReader.MaterializeInventoryItems(new[]
        {
            Row("inside", "rig"), Row("rig", "STASH"), Row("sorted", "sort"),
            Row("case", "gear", "SecuredContainer"), Row("safe", "case"),
            Row("bag", "gear", "Backpack"), Row("carried", "bag"),
            Row("task", "raid"), Row("stored", "quest"), Row("tool", "hideout"),
            Row("letter", "mail"), Row("orphan", "unknown"), Row("a", "b"), Row("b", "a")
        }, roots);

        foreach (var item in inventory.Items)
        {
            var expected = item.Id switch
            {
                "inside" or "rig" or "sorted" => InventoryLocation.Stash,
                "case" or "safe" => InventoryLocation.SecuredContainer,
                "bag" or "carried" => InventoryLocation.Carried,
                _ => InventoryLocation.Excluded
            };
            Assert.Equal(expected, inventory.GetGeneralLocation(item));
            Assert.Equal(expected == InventoryLocation.Stash, inventory.IsWithinSpendableScope(item));
            Assert.Equal(expected, inventory.GetGeneralLocation(item with { }));
        }
    }

    [Fact]
    public void SpendabilityRetainsStashAncestorLimitAndFlatFallback()
    {
        var rows = Enumerable.Range(1, 65).Select(depth => new { Id = depth.ToString(CultureInfo.InvariantCulture), ParentId = (depth - 1).ToString(CultureInfo.InvariantCulture) }).ToArray();
        var inventory = PmcProfileReader.MaterializeInventoryItems(rows, new { Stash = "0" });
        Assert.True(inventory.IsWithinSpendableScope(inventory.Items[63]));
        Assert.False(inventory.IsWithinSpendableScope(inventory.Items[64]));
        Assert.Equal(InventoryLocation.Stash, inventory.GetGeneralLocation(inventory.Items[64]));

        var flat = PmcProfileReader.MaterializeInventoryItems(rows, new { Equipment = "other" });
        Assert.True(flat.IsWithinSpendableScope(flat.Items[64]));
        Assert.Equal(InventoryLocation.Excluded, flat.GetGeneralLocation(flat.Items[64]));
    }

    [Theory]
    [InlineData("gear")]
    [InlineData("raid")]
    [InlineData("quest")]
    public void DeepItemsUnderNonSpendableRootsStayBlockedWithoutStash(string root)
    {
        var rows = Enumerable.Range(1, 66).Select(depth => new
        {
            Id = depth.ToString(CultureInfo.InvariantCulture),
            ParentId = depth == 1 ? root : (depth - 1).ToString(CultureInfo.InvariantCulture)
        }).ToArray();
        var inventory = PmcProfileReader.MaterializeInventoryItems(rows,
            new { Equipment = "gear", QuestRaidItems = "raid", QuestStashItems = "quest" });
        Assert.Null(inventory.StashRootId);
        Assert.False(inventory.IsWithinSpendableScope(inventory.Items[63]));
        Assert.False(inventory.IsWithinSpendableScope(inventory.Items[^1]));
        Assert.False(inventory.IsWithinSpendableScope(inventory.Items[^1] with { }));
    }
}
