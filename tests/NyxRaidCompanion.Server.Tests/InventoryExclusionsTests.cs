using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using Xunit;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

public sealed class InventoryExclusionsTests
{
    private const string CarBatteryTpl = "5733279d245977289b77ec24";
    private const string Dorm206KeyTpl = "5938603e86f77435642354f4";
    private const string BearDogtagTpl = "59f32bb586f774757e1e8442";
    private const string UsecDogtagTpl = "59f32c3b86f77472a31742f0";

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
}
