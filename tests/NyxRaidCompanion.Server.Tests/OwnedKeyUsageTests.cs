using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

public sealed class OwnedKeyUsageTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string Dorm206KeyTpl = "5938603e86f77435642354f4";

    [Fact]
    public void OwnedKeyStatusExtractorHandlesExhaustedKeysAndInvalidatesItemsVersionWhenPouchKeyDecrementsWithStashSpare()
    {
        const string stashRoot = "660000000000000000000001";
        const string equipmentRoot = "660000000000000000000002";
        const string pouchId = "660000000000000000000003";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(Dorm206KeyTpl)] = new TemplateItem
        {
            Id = new MongoId(Dorm206KeyTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { MaximumNumberOfUsage = 40 },
        };
        var itemCatalog = new SptItemTemplateCatalog(templates);
        var trackedKeys = new HashSet<string>([Dorm206KeyTpl], StringComparer.OrdinalIgnoreCase);

        // 1) 0/40 exhausted key in pouch + 40/40 spare in stash
        var exhaustedPlusSparePmc = CreateKeyPmc(
            stashRoot,
            equipmentRoot,
            pouchId,
            pouchUsedCount: 40,
            stashUsedCount: 0);
        var statusWithSpare = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(exhaustedPlusSparePmc),
            trackedKeys,
            itemCatalog));
        Assert.Equal(0, statusWithSpare.InPouchCount);
        Assert.Equal(1, statusWithSpare.InStashCount);
        Assert.Equal(1, statusWithSpare.ExhaustedCount);
        Assert.Null(statusWithSpare.PouchRemainingUses);
        Assert.Equal(40, statusWithSpare.StashRemainingUses);
        Assert.Equal(40, statusWithSpare.RemainingUses);
        Assert.Equal(40, statusWithSpare.MaxUses);

        // 2) Single 0/40 dead key in pouch
        var singleDeadPmc = CreateKeyPmc(
            stashRoot,
            equipmentRoot,
            pouchId,
            pouchUsedCount: 40,
            stashUsedCount: null);
        var singleDeadStatus = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(singleDeadPmc),
            trackedKeys,
            itemCatalog));
        Assert.Equal(0, singleDeadStatus.InPouchCount);
        Assert.Equal(0, singleDeadStatus.InStashCount);
        Assert.Equal(1, singleDeadStatus.ExhaustedCount);
        Assert.Null(singleDeadStatus.PouchRemainingUses);
        Assert.Equal(0, singleDeadStatus.RemainingUses);

        // 3) ItemsVersion changes when pouch key uses decrement (25/40 -> 24/40) even while a 40/40 stash spare exists.
        var profile = new TaskStatusProfileDto(ProfileAId, "KeyRunner", "Usec", 20);
        var invBefore = PmcProfileReader.ReadInventory(CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 15, stashUsedCount: 0));
        var invAfter = PmcProfileReader.ReadInventory(CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 16, stashUsedCount: 0));

        var keysBefore = OwnedKeyStatusExtractor.Extract(invBefore, trackedKeys, itemCatalog);
        var keysAfter = OwnedKeyStatusExtractor.Extract(invAfter, trackedKeys, itemCatalog);
        Assert.Equal(25, Assert.Single(keysBefore).PouchRemainingUses);
        Assert.Equal(40, Assert.Single(keysBefore).StashRemainingUses);
        Assert.Equal(24, Assert.Single(keysAfter).PouchRemainingUses);
        Assert.Equal(40, Assert.Single(keysAfter).StashRemainingUses);

        var counter = new ProfileInventoryCounter(itemCatalog, templates);
        var versionBefore = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-keys",
            trackedKeys,
            counter.CountRelevantItems(invBefore, trackedKeys, itemCatalog, equippedItemIds: null),
            ownedKeys: keysBefore);
        var versionAfter = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-keys",
            trackedKeys,
            counter.CountRelevantItems(invAfter, trackedKeys, itemCatalog, equippedItemIds: null),
            ownedKeys: keysAfter);

        Assert.NotEqual(versionBefore, versionAfter);
    }

    [Fact]
    public void SvmInfiniteKeysWithZeroMaxUsesAndPositiveUsageCountAreTreatedAsUnlimited()
    {
        // SptItemTemplateCatalog treats MaximumNumberOfUsage == 0 as unlimited (MaxUses == null),
        // even when a key instance in inventory already has NumberOfUsages > 0.
        const string stashRoot = "660000000000000000000001";
        const string equipmentRoot = "660000000000000000000002";
        const string pouchId = "660000000000000000000003";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(Dorm206KeyTpl)] = new TemplateItem
        {
            Id = new MongoId(Dorm206KeyTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { MaximumNumberOfUsage = 0 },
        };

        var itemCatalog = new SptItemTemplateCatalog(templates);
        Assert.False(itemCatalog.TryGetKeyMaxUses(Dorm206KeyTpl, out _));

        var pmc = CreateKeyPmc(stashRoot, equipmentRoot, pouchId, pouchUsedCount: 15, stashUsedCount: null);
        var tracked = new HashSet<string>([Dorm206KeyTpl], StringComparer.OrdinalIgnoreCase);
        var keyStatus = Assert.Single(OwnedKeyStatusExtractor.Extract(
            PmcProfileReader.ReadInventory(pmc),
            tracked,
            itemCatalog));

        Assert.Null(keyStatus.MaxUses);
        Assert.Null(keyStatus.RemainingUses);
        Assert.Equal(1, keyStatus.InPouchCount);
        Assert.Equal(0, keyStatus.ExhaustedCount);
    }

    private static PmcData CreateKeyPmc(
        string stashRoot,
        string equipmentRoot,
        string pouchId,
        int pouchUsedCount,
        int? stashUsedCount)
    {
        var items = new List<SptItem>
        {
            new() { Id = new MongoId(stashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
            new() { Id = new MongoId(equipmentRoot), Template = new MongoId("55d7217a4bdc2d86028b456d") },
            new() { Id = new MongoId(pouchId), Template = new MongoId("5857a8bc2459772bad15db29"), ParentId = equipmentRoot, SlotId = "SecuredContainer" },
            new()
            {
                Id = new MongoId("660000000000000000000501"),
                Template = new MongoId(Dorm206KeyTpl),
                ParentId = pouchId,
                SlotId = "main",
                Upd = new Upd { Key = new UpdKey { NumberOfUsages = pouchUsedCount } },
            },
        };

        if (stashUsedCount.HasValue)
        {
            items.Add(new SptItem
            {
                Id = new MongoId("660000000000000000000502"),
                Template = new MongoId(Dorm206KeyTpl),
                ParentId = stashRoot,
                SlotId = "hideout",
                Upd = new Upd { Key = new UpdKey { NumberOfUsages = stashUsedCount.Value } },
            });
        }

        return new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(stashRoot),
                Equipment = new MongoId(equipmentRoot),
                Items = items,
            },
        };
    }
}
