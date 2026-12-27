using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class InventoryAndLoadoutTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string DollarsTpl = "5696686a4bdc2da3298b456a";
    private const string EurosTpl = "569668774bdc2da2298b4568";
    private const string ParacordTpl = "5c12688486f77426843c7d32";
    private const string RedRebelTpl = "5c0126f40db834002a125382";
    private const string DogTagCategoryNodeTpl = "5448f39d4bdc2d0a728b4568";
    private const string BearDogtagTpl = "59f32bb586f774757e1e8442";
    private const string UsecDogtagTpl = "59f32c3b86f77472a31742f0";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string PlateCarrierTpl = "64a5363a9923d468a55264f2";
    private const string ArmorPlateTpl = "656f9d5900d62bcd2e02407c";
    private const string StashRoot = "660000000000000000000001";
    private const string EquipmentRoot = "660000000000000000000002";
    private const string BackpackId = "660000000000000000000003";
    private const string PouchShellId = "660000000000000000000004";
    private const string PocketsId = "660000000000000000000005";
    private const string MannequinRoot = "660000000000000000000006";
    private const string CarrierId = "660000000000000000000007";
    private const string FrontPlateId = "660000000000000000000008";
    private const string SpecialDirectId = "660000000000000000000009";
    private const string SpecialPocketId = "66000000000000000000000a";
    private const string PouchCargoId = "66000000000000000000000b";
    private const string PocketCargoId = "66000000000000000000000c";

    private static (TemplateTable Templates, SptItemTemplateCatalog Catalog, PmcData Pmc) CreateInventory()
    {
        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(PlateCarrierTpl)] = new TemplateItem
        {
            Id = new MongoId(PlateCarrierTpl),
            Type = "Item",
            Properties = new TemplateItemProperties(),
        };
        templates.Items[new MongoId(ArmorPlateTpl)] = new TemplateItem
        {
            Id = new MongoId(ArmorPlateTpl),
            Type = "Item",
            Properties = new TemplateItemProperties
            {
                MaxDurability = 85d,
                Durability = 85d,
            },
        };
        templates.Items[new MongoId(DogTagCategoryNodeTpl)] = new TemplateItem
        {
            Properties = default!,
            Id = new MongoId(DogTagCategoryNodeTpl),
            Type = "Node",
        };
        templates.Items[new MongoId(BearDogtagTpl)] = new TemplateItem
        {
            Properties = default!,
            Id = new MongoId(BearDogtagTpl),
            Parent = new MongoId(DogTagCategoryNodeTpl),
            Type = "Item",
        };
        templates.Items[new MongoId(UsecDogtagTpl)] = new TemplateItem
        {
            Properties = default!,
            Id = new MongoId(UsecDogtagTpl),
            Parent = new MongoId(DogTagCategoryNodeTpl),
            Type = "Item",
        };
        var itemCatalog = new SptItemTemplateCatalog(templates);

        var pmc = new PmcData
        {
            Info = new SptInfo
            {
                Nickname = "Operator",
                Side = "Usec",
                Level = 35,
                GameVersion = "standard",
            },
            Inventory = new BotBaseInventory
            {
                Stash = new MongoId(StashRoot),
                Equipment = new MongoId(EquipmentRoot),
                HideoutAreaStashes = new Dictionary<string, MongoId>
                {
                    ["PlaceOfFame"] = new MongoId(MannequinRoot),
                },
                Items =
                [
                    new SptItem { Id = new MongoId(StashRoot), Template = new MongoId("566abbc34bdc2d92178b4576") },
                        new SptItem { Id = new MongoId(EquipmentRoot), Template = new MongoId("55d7217a4bdc2d86028b456d") },
                        new SptItem { Id = new MongoId(MannequinRoot), Template = new MongoId("64381b582bb1c50236000001") },
                        new SptItem { Id = new MongoId(BackpackId), Template = new MongoId("545cdae64bdc2d39198b4568"), ParentId = EquipmentRoot, SlotId = "Backpack" },
                        new SptItem { Id = new MongoId(PouchShellId), Template = new MongoId("5857a8bc2459772bad15db29"), ParentId = EquipmentRoot, SlotId = "SecuredContainer" },
                        new SptItem { Id = new MongoId(PocketsId), Template = new MongoId("627a4e6b255f7527fb05a0f6"), ParentId = EquipmentRoot, SlotId = "Pockets" },
                        new SptItem { Id = new MongoId(SpecialDirectId), Template = new MongoId(ParacordTpl), ParentId = EquipmentRoot, SlotId = "SpecialSlot1" },
                        new SptItem { Id = new MongoId(SpecialPocketId), Template = new MongoId(RedRebelTpl), ParentId = PocketsId, SlotId = "SpecialSlot2" },

                        // FIR Salewas: 2 in Backpack (Carried) + 1 in SecuredContainer (pouch cargo) + 4 in Stash -> Count = 7, CarriedCount = 3
                        new SptItem { Id = new MongoId("660000000000000000000011"), Template = new MongoId(SalewaTpl), ParentId = BackpackId, SlotId = "main", Upd = new Upd { StackObjectsCount = 2, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId(PouchCargoId), Template = new MongoId(SalewaTpl), ParentId = PouchShellId, SlotId = "main", Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true } },
                        new SptItem { Id = new MongoId("660000000000000000000012"), Template = new MongoId(SalewaTpl), ParentId = StashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 4, SpawnedInSession = true } },

                        // Non-FIR Salewas solely in Stash -> Count = 5, CarriedCount = 0
                        new SptItem { Id = new MongoId("660000000000000000000013"), Template = new MongoId(SalewaTpl), ParentId = StashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 5, SpawnedInSession = false } },

                        // Regular pocket cargo (NOT equipped)
                        new SptItem { Id = new MongoId(PocketCargoId), Template = new MongoId(AmmoTpl), ParentId = PocketsId, SlotId = "pocket1", Upd = new Upd { StackObjectsCount = 30 } },

                        // Plate carrier in stash with degraded plate (35/35 repairable vs 85 factory template MaxDurability)
                        new SptItem { Id = new MongoId(CarrierId), Template = new MongoId(PlateCarrierTpl), ParentId = StashRoot, SlotId = "hideout", Upd = new Upd { SpawnedInSession = true } },
                        new SptItem
                        {
                            Id = new MongoId(FrontPlateId),
                            Template = new MongoId(ArmorPlateTpl),
                            ParentId = CarrierId,
                            SlotId = "Front_plate",
                            Upd = new Upd
                            {
                                Repairable = new UpdRepairable { Durability = 35d, MaxDurability = 35d },
                            },
                        },

                        // Spendable cash: 100k RUB in Stash + 50k RUB in SecuredContainer = 150k RUB
                        new SptItem { Id = new MongoId("660000000000000000000021"), Template = new MongoId(RoublesTpl), ParentId = StashRoot, SlotId = "hideout", Upd = new Upd { StackObjectsCount = 100_000 } },
                        new SptItem { Id = new MongoId("660000000000000000000022"), Template = new MongoId(RoublesTpl), ParentId = PouchShellId, SlotId = "main", Upd = new Upd { StackObjectsCount = 50_000 } },

                        // Cash inside HideoutAreaStashes (InventoryLocation.Excluded) -> MUST be excluded!
                        new SptItem { Id = new MongoId("660000000000000000000023"), Template = new MongoId(RoublesTpl), ParentId = MannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 500_000 } },
                        new SptItem { Id = new MongoId("660000000000000000000024"), Template = new MongoId(DollarsTpl), ParentId = MannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 2_500 } },
                        new SptItem { Id = new MongoId("660000000000000000000025"), Template = new MongoId(EurosTpl), ParentId = MannequinRoot, SlotId = "main", Upd = new Upd { StackObjectsCount = 1_800 } },
                    ],
            },
        };

        return (templates, itemCatalog, pmc);
    }

    [Fact]
    public void EquippedContainersExcludeTheirCargo()
    {
        var (_, _, pmc) = CreateInventory();
        var parsedInventory = PmcProfileReader.ReadInventory(pmc);

        // Loadout equippedItemIds: marks SecuredContainer shell and SpecialSlot items without marking pouch or pocket cargo.
        var loadoutExtractor = new PmcLoadoutSnapshotExtractor();
        var (_, equippedItemIds) = loadoutExtractor.ExtractWithEquippedIds(parsedInventory, displayNameResolver: null);
        Assert.Contains(PouchShellId, equippedItemIds);
        Assert.Contains(SpecialDirectId, equippedItemIds);
        Assert.Contains(SpecialPocketId, equippedItemIds);
        Assert.DoesNotContain(PouchCargoId, equippedItemIds);
        Assert.DoesNotContain(PocketCargoId, equippedItemIds);

    }

    [Fact]
    public void CarriedCountsExcludeStashAndPlatesUseFactoryDurability()
    {
        var (templates, itemCatalog, pmc) = CreateInventory();
        var parsedInventory = PmcProfileReader.ReadInventory(pmc);

        // Loadout equippedItemIds: marks SecuredContainer shell and SpecialSlot items without marking pouch or pocket cargo.
        var loadoutExtractor = new PmcLoadoutSnapshotExtractor();
        var (_, equippedItemIds) = loadoutExtractor.ExtractWithEquippedIds(parsedInventory, displayNameResolver: null);
        var counter = new ProfileInventoryCounter(itemCatalog, templates);
        var relevant = new HashSet<string>([SalewaTpl, PlateCarrierTpl], StringComparer.OrdinalIgnoreCase);
        var stacks = counter.CountRelevantItems(parsedInventory, relevant, itemCatalog, equippedItemIds);

        var firSalewaStack = Assert.Single(stacks, static s => s.TemplateId == SalewaTpl && s.FoundInRaid);
        Assert.Equal(7L, firSalewaStack.Count);
        Assert.Equal(3L, firSalewaStack.CarriedCount);

        var stashSalewaStack = Assert.Single(stacks, static s => s.TemplateId == SalewaTpl && !s.FoundInRaid);
        Assert.Equal(5L, stashSalewaStack.Count);
        Assert.Equal(0L, stashSalewaStack.CarriedCount);

        var carrierStack = Assert.Single(stacks, static s => s.TemplateId == PlateCarrierTpl);
        Assert.NotNull(carrierStack.DurabilityPercent);
        Assert.Equal(35d / 85d * 100d, carrierStack.DurabilityPercent!.Value, precision: 6);

    }

    [Fact]
    public void DogtagBarterExpandsBothFactions()
    {
        var (_, itemCatalog, _) = CreateInventory();
        var barterExpanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var barterOffers = new Dictionary<string, IReadOnlyList<TraderItemOfferDto>>(StringComparer.OrdinalIgnoreCase)
        {
            [LedxTpl] =
            [
                new TraderItemOfferDto(
                        AssortId: "assort-dogtag-barter",
                        ItemTpl: LedxTpl,
                        TraderId: PraporId,
                        TraderName: "Prapor",
                        LoyaltyLevel: 3,
                        IsBarter: true,
                        Costs:
                        [
                            new TraderOfferCostItemDto(DogTagCategoryNodeTpl, "Dogtag", 10, IsCurrency: false, DogtagMinLevel: 15),
                        ]),
                ],
        };
        ProfileRequiredItemInventorySnapshotProvider.AddBarterCostTemplateIds(barterExpanded, barterOffers, itemCatalog);
        Assert.Contains(BearDogtagTpl, barterExpanded);
        Assert.Contains(UsecDogtagTpl, barterExpanded);
        Assert.DoesNotContain(DogTagCategoryNodeTpl, barterExpanded);

    }

    [Fact]
    public void SpendableCashExcludesMannequinStashes()
    {
        ProfileRequiredItemInventorySnapshotProvider.InvalidateStaticCache();
        using var tempDir = new TempTestDirectory();
        var (templates, itemCatalog, pmc) = CreateInventory();
        var counter = new ProfileInventoryCounter(itemCatalog, templates);
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var jsonUtil = CreateJsonUtil();
        var profileResolver = CreateProfileResolver(
            logger,
            IOPath.Combine(tempDir.FullName, "profile-sel.json"),
            new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                CharacterData = new Characters { PmcData = pmc },
            });
        var indexProvider = CreatePreloadedTaskIndexProvider(
            CreateEmptyTree("idx-cash-check"),
            tempDir.FullName,
            jsonUtil,
            logger);
        var itemsProvider = new ProfileRequiredItemInventorySnapshotProvider(
            profileResolver,
            indexProvider,
            counter,
            new HideoutCatalogFileService(CreateHideoutTable(), jsonUtil),
            new RaidBoardSnapshotCache(),
            itemCatalog,
            jsonUtil);

        var itemsSnapshot = itemsProvider.Build(ProfileAId);
        Assert.NotNull(itemsSnapshot.CashBalances);
        Assert.Equal(150_000L, itemsSnapshot.CashBalances!.Rub);
        Assert.Equal(0L, itemsSnapshot.CashBalances.Usd);
        Assert.Equal(0L, itemsSnapshot.CashBalances.Eur);
    }
}
