using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;
using SptProfile = SPTarkov.Server.Core.Models.Eft.Profile.SptProfile;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class PmcLoadoutSnapshotTests
{
    private const string EquipmentId = "600000000000000000000001";
    private const string TaskRaidId = "600000000000000000000002";
    private const string TaskStashId = "600000000000000000000003";
    private const string StashId = "600000000000000000000004";

    private const string TplAk = "700000000000000000000001";
    private const string TplPistol = "700000000000000000000002";
    private const string TplKnife = "700000000000000000000003";
    private const string TplHandguard = "700000000000000000000004";
    private const string TplGrip = "700000000000000000000005";
    private const string TplRail = "700000000000000000000006";
    private const string TplHelmet = "700000000000000000000007";
    private const string TplNvgMount = "700000000000000000000008";
    private const string TplNvg = "700000000000000000000009";
    private const string TplHelmetPlate = "700000000000000000000010";
    private const string TplHelmetSoft = "700000000000000000000011";
    private const string TplModPlate = "700000000000000000000012";
    private const string TplRig = "700000000000000000000013";
    private const string TplRigSoft = "700000000000000000000014";
    private const string TplRigPlate1 = "700000000000000000000015";
    private const string TplRigPlate2 = "700000000000000000000016";
    private const string TplSalewa = "700000000000000000000017";
    private const string TplMarker = "700000000000000000000018";
    private const string TplCms = "700000000000000000000019";
    private const string TplBackpack = "700000000000000000000020";
    private const string TplCase = "700000000000000000000021";
    private const string TplAmmo = "700000000000000000000022";
    private const string TplStashOnly = "700000000000000000000023";
    private const string TplPouch = "700000000000000000000024";
    private const string TplWatch = "700000000000000000000025";
    private const string TplDoc = "700000000000000000000026";
    private const string TplMosin = "700000000000000000000027";
    private const string TplM4 = "700000000000000000000028";
    private const string TplReceiver = "700000000000000000000029";
    private const string TplBarrel = "700000000000000000000030";
    private const string TplMuzzle = "700000000000000000000031";
    private const string TplShield = "700000000000000000000032";
    private const string TplFaceCover = "700000000000000000000033";
    private const string TplEarpiece = "700000000000000000000034";
    private const string TplEyewear = "700000000000000000000035";
    private const string TplArmBand = "700000000000000000000036";
    private const string TplArmorVest = "700000000000000000000037";
    private const string TplArmorSoft = "700000000000000000000038";
    private const string TplArmorPlate1 = "700000000000000000000039";
    private const string TplArmorPlate2 = "700000000000000000000040";
    private const string TplNestedRig = "700000000000000000000041";
    private const string TplIfak = "700000000000000000000042";
    private const string TplSecuredCase = "700000000000000000000043";
    private const string TplStim = "700000000000000000000044";

    [Fact]
    public void ArmorPlatesAndConsumableResourcesContributeDurabilityPercentages()
    {
        var medTpl = new MongoId(TplSalewa);
        var repairTpl = new MongoId(TplCms);
        var templates = new TemplateTable
        {
            Character = [],
            CustomisationStorage = [],
            Items = new Dictionary<MongoId, TemplateItem>
            {
                [medTpl] = new TemplateItem { Id = medTpl, Properties = new TemplateItemProperties { MaxHpResource = 400 } },
                [repairTpl] = new TemplateItem { Id = repairTpl, Properties = new TemplateItemProperties { MaxRepairResource = 1000 } },
            },
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = [],
            CustomAchievements = [],
            LocationServices = null!,
            MainQuestNotes = [],
            MainQuests = null!,
            QuestChains = null!,
            VariableGroups = [],
            QuestVariables = [],
            SubtitleTracks = [],
            Tapes = [],
            Endings = null!,
            LeagueRanks = []
        };
        var items = new object[]
        {
            new { Id = "armor", Template = TplArmorVest, ParentId = "stash", SlotId = "hideout" },
            new { Id = "plate", Template = TplArmorPlate1, ParentId = "armor", SlotId = "Plate_front",
                Upd = new { Repairable = new { Durability = 20, MaxDurability = 50 } } },
            new { Id = "lining", Template = TplArmorSoft, ParentId = "armor", SlotId = "Soft_insert_front",
                Upd = new { Repairable = new { Durability = 70, MaxDurability = 100 } } },
            new { Id = "med", Template = TplSalewa, ParentId = "stash", SlotId = "hideout",
                Upd = new { MedKit = new { HpResource = 300 } } },
            new { Id = "repair", Template = TplCms, ParentId = "stash", SlotId = "hideout",
                Upd = new { RepairKit = new { Resource = 250 } } },
        };

        var counter = new ProfileInventoryCounter(new SptItemTemplateCatalog(templates), templates);
        var stacks = counter.CountRelevantItems(items, new HashSet<string> { TplArmorVest, TplSalewa, TplCms })
            .ToDictionary(static stack => stack.TemplateId);

        Assert.Equal(60d, stacks[TplArmorVest].DurabilityPercent);
        Assert.Equal(75d, stacks[TplSalewa].DurabilityPercent);
        Assert.Equal(25d, stacks[TplCms].DurabilityPercent);
    }

    [Fact]
    public void WeaponAmmunitionIsExcludedAndSpecialSlotSubtreesAreMarkedProtected()
    {
        var pmc = new { Inventory = new { Equipment = EquipmentId } };
        var items = new object[]
        {
            new { Id = "weapon", Template = TplAk, ParentId = EquipmentId, SlotId = "FirstPrimaryWeapon" },
            new { Id = "mod", Template = TplGrip, ParentId = "weapon", SlotId = "mod_foregrip" },
            new { Id = "round1", Template = TplAmmo, ParentId = "weapon", SlotId = "patron_in_weapon_000" },
            new { Id = "round2", Template = TplRail, ParentId = "mod", SlotId = "cartridges" },
            new { Id = "pockets", Template = TplPouch, ParentId = EquipmentId, SlotId = "Pockets" },
            new { Id = "special", Template = TplCase, ParentId = "pockets", SlotId = "SpecialSlot2" },
            new { Id = "special-child", Template = TplMarker, ParentId = "special", SlotId = "main" },
            new { Id = "med", Template = TplSalewa, ParentId = "pockets", SlotId = "pocket1" },
        };

        var snapshot = new PmcLoadoutSnapshotExtractor().Extract(pmc, items);
        var weapon = Assert.Single(snapshot.EquippedWeapons);
        Assert.Equal(TplGrip, Assert.Single(weapon.AttachedMods).TemplateId);

        var specialCase = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplCase);
        Assert.Equal(0, specialCase.InSecuredContainerCount);
        Assert.Equal(1, specialCase.InSpecialSlotCount);
        var marker = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplMarker);
        Assert.Equal(0, marker.InSecuredContainerCount);
        Assert.Equal(1, marker.InSpecialSlotCount);
        var pocketMed = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplSalewa);
        Assert.Equal(0, pocketMed.InSecuredContainerCount);
        Assert.Equal(0, pocketMed.InSpecialSlotCount);
    }

    [Fact]
    public void ExtractorHandlesSptPmcDataWithWeaponsModsGearArmorExclusionCarriedAndTaskItems()
    {
        var (_, displayNameResolver) = CreateResolvers(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{TplAk} name"] = "AK-74N",
            [$"{TplM4} name"] = "M4A1",
            [$"{TplPistol} name"] = "PM",
            [$"{TplKnife} name"] = "6x5 Bayonet",
            [$"{TplHandguard} name"] = "B-10M Handguard",
            [$"{TplGrip} name"] = "RK-1 Grip",
            [$"{TplRail} name"] = "Rail Cover",
            [$"{TplReceiver} name"] = "M4A1 Upper",
            [$"{TplBarrel} name"] = "260mm Barrel",
            [$"{TplMuzzle} name"] = "RC2 Suppressor",
            [$"{TplHelmet} name"] = "Ops-Core FAST",
            [$"{TplNvgMount} name"] = "Wilcox Shroud",
            [$"{TplNvg} name"] = "GPNVG-18",
            [$"{TplShield} name"] = "FAST Multi-Hit Visor",
            [$"{TplFaceCover} name"] = "Momex Balaclava",
            [$"{TplEarpiece} name"] = "ComTac 4",
            [$"{TplEyewear} name"] = "Condor Glasses",
            [$"{TplArmBand} name"] = "Armband Red",
            [$"{TplArmorVest} name"] = "Slick Plate Carrier",
            [$"{TplRig} name"] = "Crye AVS",
            [$"{TplBackpack} name"] = "Attack 2",
            [$"{TplSalewa} name"] = "Salewa",
            [$"{TplCms} name"] = "CMS",
            [$"{TplNestedRig} name"] = "Tarzan M22",
            [$"{TplIfak} name"] = "IFAK",
            [$"{TplSecuredCase} name"] = "Injector Case",
            [$"{TplStim} name"] = "SJ6",
            [$"{TplWatch} name"] = "Bronze Pocket Watch",
            [$"{TplDoc} name"] = "Case 0052",
        });

        var akId = new MongoId("610000000000000000000001");
        var handguardId = new MongoId("610000000000000000000002");
        var pistolId = new MongoId("610000000000000000000003");
        var knifeId = new MongoId("610000000000000000000004");
        var helmetId = new MongoId("610000000000000000000005");
        var mountId = new MongoId("610000000000000000000006");
        var rigId = new MongoId("610000000000000000000007");
        var pocketsId = new MongoId("610000000000000000000008");
        var securedId = new MongoId("610000000000000000000009");
        var backpackId = new MongoId("610000000000000000000010");
        var caseInBackpackId = new MongoId("610000000000000000000011");
        var pouchContainerId = new MongoId("610000000000000000000012");
        var m4Id = new MongoId("610000000000000000000013");
        var receiverId = new MongoId("610000000000000000000014");
        var barrelId = new MongoId("610000000000000000000015");
        var armorVestId = new MongoId("610000000000000000000016");
        var nestedRigInBackpackId = new MongoId("610000000000000000000017");
        var caseInSecuredId = new MongoId("610000000000000000000018");

        var pmc = new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Equipment = new MongoId(EquipmentId),
                QuestRaidItems = new MongoId(TaskRaidId),
                QuestStashItems = new MongoId(TaskStashId),
                Stash = new MongoId(StashId),
                Items =
                [
                    // Root containers (should never leak into gear/carried/task lists)
                    MakeSptItem(EquipmentId, "55d7217a4bdc2d86028b456d", null, null),
                    MakeSptItem(TaskRaidId, "5963866286f7747bf429b572", null, null),
                    MakeSptItem(TaskStashId, "5963866b86f7747bfa1c4462", null, null),

                    // Weapons intentionally out of order, including deep nested mod chain (mod_reciever -> mod_barrel -> mod_muzzle)
                    MakeSptItem(knifeId, TplKnife, EquipmentId, "Scabbard"),
                    MakeSptItem(pistolId, TplPistol, EquipmentId, "Holster"),
                    MakeSptItem(m4Id, TplM4, EquipmentId, "SecondPrimaryWeapon"),
                    MakeSptItem(receiverId, TplReceiver, m4Id, "mod_reciever"),
                    MakeSptItem(barrelId, TplBarrel, receiverId, "mod_barrel"),
                    MakeSptItem("610000000000000000000027", TplMuzzle, barrelId, "mod_muzzle"),
                    MakeSptItem(akId, TplAk, EquipmentId, "FirstPrimaryWeapon"),
                    MakeSptItem(handguardId, TplHandguard, akId, "mod_handguard"),
                    MakeSptItem("610000000000000000000020", TplGrip, handguardId, "mod_foregrip"),
                    MakeSptItem("610000000000000000000021", TplRail, handguardId, "mod_mount_000"),
                    MakeSptItem("610000000000000000000022", TplRail, handguardId, "mod_mount_001"), // duplicate tpl

                    // All worn gear slots + helmet-mounted accessories (mod_nvg, mod_shield) + excluded armor inserts
                    MakeSptItem(helmetId, TplHelmet, EquipmentId, "Headwear"),
                    MakeSptItem(mountId, TplNvgMount, helmetId, "mod_mount"),
                    MakeSptItem("610000000000000000000023", TplNvg, mountId, "mod_nvg"),
                    MakeSptItem("610000000000000000000028", TplShield, helmetId, "mod_shield"),
                    MakeSptItem("610000000000000000000024", TplHelmetPlate, helmetId, "Helmet_top"),
                    MakeSptItem("610000000000000000000025", TplHelmetSoft, helmetId, "Soft_armor_top"),
                    MakeSptItem("610000000000000000000026", TplModPlate, helmetId, "mod_plate"),
                    MakeSptItem("610000000000000000000070", TplFaceCover, EquipmentId, "FaceCover"),
                    MakeSptItem("610000000000000000000071", TplEarpiece, EquipmentId, "Earpiece"),
                    MakeSptItem("610000000000000000000072", TplEyewear, EquipmentId, "Eyewear"),
                    MakeSptItem("610000000000000000000073", TplArmBand, EquipmentId, "ArmBand"),
                    MakeSptItem(armorVestId, TplArmorVest, EquipmentId, "ArmorVest"),
                    MakeSptItem("610000000000000000000074", TplArmorSoft, armorVestId, "Soft_armor_front"),
                    MakeSptItem("610000000000000000000075", TplArmorPlate1, armorVestId, "Front_plate"),
                    MakeSptItem("610000000000000000000076", TplArmorPlate2, armorVestId, "Plate_back"),

                    // TacticalVest with armor inserts AND carried cargo across multiple grid cells
                    MakeSptItem(rigId, TplRig, EquipmentId, "TacticalVest"),
                    MakeSptItem("610000000000000000000030", TplRigSoft, rigId, "Soft_armor_front"),
                    MakeSptItem("610000000000000000000031", TplRigPlate1, rigId, "Front_plate"),
                    MakeSptItem("610000000000000000000032", TplRigPlate2, rigId, "Plate_back"),
                    MakeSptItem("610000000000000000000033", TplSalewa, rigId, "1", stack: 1, fir: true),
                    MakeSptItem("610000000000000000000034", TplAmmo, rigId, "2", stack: 15, fir: false),

                    // Pockets + SpecialSlot + SecuredContainer (with nested case) + Backpack (with nested case & rig)
                    MakeSptItem(pocketsId, "557ffd194bdc2d28148b457f", EquipmentId, "Pockets"),
                    MakeSptItem("610000000000000000000040", TplSalewa, pocketsId, "pocket1", stack: 2, fir: false),
                    MakeSptItem("610000000000000000000041", TplMarker, pocketsId, "SpecialSlot1", stack: 1, fir: false),

                    MakeSptItem(securedId, "5857a8bc2459772bad15db29", EquipmentId, "SecuredContainer"),
                    MakeSptItem("610000000000000000000042", TplCms, securedId, "main", stack: 1, fir: false),
                    MakeSptItem("610000000000000000000043", TplSalewa, securedId, "main", stack: 1, fir: true),
                    MakeSptItem(caseInSecuredId, TplSecuredCase, securedId, "main", stack: 1, fir: false),
                    MakeSptItem("610000000000000000000045", TplStim, caseInSecuredId, "main", stack: 2, fir: true),

                    MakeSptItem(backpackId, TplBackpack, EquipmentId, "Backpack"),
                    MakeSptItem(caseInBackpackId, TplCase, backpackId, "main", stack: 1, fir: false),
                    MakeSptItem("610000000000000000000044", TplAmmo, caseInBackpackId, "main", stack: 30, fir: true),
                    MakeSptItem(nestedRigInBackpackId, TplNestedRig, backpackId, "main", stack: 1, fir: false),
                    MakeSptItem("610000000000000000000046", TplIfak, nestedRigInBackpackId, "1", stack: 1, fir: false),

                    // Stash item (should NOT appear in equipped/carried/task)
                    MakeSptItem("610000000000000000000050", TplStashOnly, StashId, "hideout", stack: 5, fir: true),

                    // TaskRaidItems (direct + nested) & TaskStashItems
                    MakeSptItem(pouchContainerId, TplPouch, TaskRaidId, "main"),
                    MakeSptItem("610000000000000000000060", TplWatch, pouchContainerId, "main"),
                    MakeSptItem("610000000000000000000061", TplDoc, TaskStashId, "main"),
                ],
            },
        };

        var extractor = new PmcLoadoutSnapshotExtractor();
        var snapshot = extractor.Extract(pmc, displayNameResolver: displayNameResolver);

        // Weapons sorted FirstPrimaryWeapon -> SecondPrimaryWeapon -> Holster -> Scabbard
        Assert.Equal(4, snapshot.EquippedWeapons.Count);
        Assert.Equal(["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Scabbard"], snapshot.EquippedWeapons.Select(static w => w.SlotId));
        Assert.Equal("AK-74N", snapshot.EquippedWeapons[0].Label);
        Assert.Equal("M4A1", snapshot.EquippedWeapons[1].Label);

        // Weapon mods deduplicated & sorted by Label then TemplateId, SlotId is null
        var akMods = snapshot.EquippedWeapons[0].AttachedMods;
        Assert.Equal(3, akMods.Count);
        Assert.All(akMods, static mod => Assert.Null(mod.SlotId));
        Assert.Equal(["B-10M Handguard", "Rail Cover", "RK-1 Grip"], akMods.Select(static m => m.Label));

        // Deep nested mod chain: mod_reciever -> mod_barrel -> mod_muzzle
        var m4Mods = snapshot.EquippedWeapons[1].AttachedMods;
        Assert.Equal(3, m4Mods.Count);
        Assert.All(m4Mods, static mod => Assert.Null(mod.SlotId));
        Assert.Equal(["260mm Barrel", "M4A1 Upper", "RC2 Suppressor"], m4Mods.Select(static m => m.Label));

        // Gear: Headwear + mod_mount + mod_nvg + mod_shield, FaceCover, Earpiece, Eyewear, ArmBand, ArmorVest, TacticalVest, Backpack
        Assert.Equal(
            [
                new LoadoutItemRefDto(TplHelmet, "Ops-Core FAST", "Headwear"),
                new LoadoutItemRefDto(TplNvgMount, "Wilcox Shroud", "mod_mount"),
                new LoadoutItemRefDto(TplNvg, "GPNVG-18", "mod_nvg"),
                new LoadoutItemRefDto(TplShield, "FAST Multi-Hit Visor", "mod_shield"),
                new LoadoutItemRefDto(TplFaceCover, "Momex Balaclava", "FaceCover"),
                new LoadoutItemRefDto(TplEarpiece, "ComTac 4", "Earpiece"),
                new LoadoutItemRefDto(TplEyewear, "Condor Glasses", "Eyewear"),
                new LoadoutItemRefDto(TplArmBand, "Armband Red", "ArmBand"),
                new LoadoutItemRefDto(TplArmorVest, "Slick Plate Carrier", "ArmorVest"),
                new LoadoutItemRefDto(TplRig, "Crye AVS", "TacticalVest"),
                new LoadoutItemRefDto(TplBackpack, "Attack 2", "Backpack"),
            ],
            snapshot.EquippedGear);

        // Armor inserts (Soft_armor_*, *_plate, Plate_*, Helmet_*) excluded from both EquippedGear and CarriedItems
        var excludedTemplates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            TplHelmetPlate,
            TplHelmetSoft,
            TplModPlate,
            TplArmorSoft,
            TplArmorPlate1,
            TplArmorPlate2,
            TplRigSoft,
            TplRigPlate1,
            TplRigPlate2,
        };
        Assert.DoesNotContain(snapshot.EquippedGear, g => excludedTemplates.Contains(g.TemplateId));
        Assert.DoesNotContain(snapshot.CarriedItems, c => excludedTemplates.Contains(c.TemplateId));
        Assert.DoesNotContain(snapshot.CarriedItems, static c => c.TemplateId is TplStashOnly or TplBackpack or TplRig or TplArmorVest);

        var salewa = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplSalewa);
        Assert.Equal("Salewa", salewa.Label);
        Assert.Equal(4, salewa.Count); // 1 in rig (FIR) + 2 in pockets + 1 in secured (FIR)
        Assert.Equal(2, salewa.FirCount);
        Assert.Equal(1, salewa.InSecuredContainerCount);

        var cms = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplCms);
        Assert.Equal(1, cms.Count);
        Assert.Equal(0, cms.FirCount);
        Assert.Equal(1, cms.InSecuredContainerCount);

        var stim = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplStim);
        Assert.Equal(2, stim.Count);
        Assert.Equal(2, stim.FirCount);
        Assert.Equal(2, stim.InSecuredContainerCount);

        var securedCase = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplSecuredCase);
        Assert.Equal(1, securedCase.Count);
        Assert.Equal(1, securedCase.InSecuredContainerCount);

        var ammo = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplAmmo);
        Assert.Equal(45, ammo.Count); // 15 in rig cell 2 + 30 FIR in backpack case
        Assert.Equal(30, ammo.FirCount);
        Assert.Equal(0, ammo.InSecuredContainerCount);

        var ifak = Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == TplIfak);
        Assert.Equal(1, ifak.Count);
        Assert.Equal(0, ifak.InSecuredContainerCount);

        Assert.Contains(snapshot.CarriedItems, static c => c.TemplateId == TplMarker && c.Count == 1);
        Assert.Contains(snapshot.CarriedItems, static c => c.TemplateId == TplCase && c.Count == 1);
        Assert.Contains(snapshot.CarriedItems, static c => c.TemplateId == TplNestedRig && c.Count == 1);

        // Task inventory excludes both root containers (TaskRaidId and TaskStashId)
        Assert.Equal(2, snapshot.TaskRaidItems.Count);
        Assert.Contains(snapshot.TaskRaidItems, static q =>
            q.ItemId == "610000000000000000000060" && q.TemplateId == TplWatch && q.Label == "Bronze Pocket Watch");
        Assert.DoesNotContain(snapshot.TaskRaidItems, static q => q.ItemId == TaskRaidId);

        var taskStash = Assert.Single(snapshot.TaskStashItems);
        Assert.Equal("610000000000000000000061", taskStash.ItemId);
        Assert.Equal(TplDoc, taskStash.TemplateId);
        Assert.Equal("Case 0052", taskStash.Label);
        Assert.DoesNotContain(snapshot.TaskStashItems, static q => q.ItemId == TaskStashId);
    }

    [Fact]
    public void ExtractorHandlesPocoInventoryAndBreaksParentCyclesSafely()
    {
        var pocoPmc = new
        {
            inventory = new
            {
                equipment = "eq-root",
                questRaidItems = "qr-root",
                questStashItems = "qs-root",
                items = new object[]
                {
                    new { _id = "qr-root", _tpl = "tpl-qr-root" },
                    new { _id = "qs-root", _tpl = "tpl-qs-root" },
                    new { _id = "w-1", _tpl = "tpl-m4", parentId = "eq-root", slotId = "SecondPrimaryWeapon" },
                    new { _id = "wmod-a", _tpl = "tpl-wmod-a", parentId = "w-1", slotId = "mod_reciever" },
                    new { _id = "wmod-b", _tpl = "tpl-wmod-b", parentId = "wmod-a", slotId = "mod_barrel" },
                    new { _id = "wmod-a", _tpl = "tpl-wmod-a", parentId = "wmod-b", slotId = "mod_cycle" },
                    new { _id = "w-1", _tpl = "tpl-wmod-self", parentId = "w-1", slotId = "mod_muzzle" },
                    new { _id = "bp-1", _tpl = "tpl-bp", parentId = "eq-root", slotId = "Backpack" },
                    new { _id = "bp-a", _tpl = "tpl-bp-a", parentId = "bp-1", slotId = "main" },
                    new { _id = "bp-b", _tpl = "tpl-bp-b", parentId = "bp-a", slotId = "main" },
                    new { _id = "bp-a", _tpl = "tpl-bp-a", parentId = "bp-b", slotId = "main" },
                    new { _id = "rig-1", _tpl = "tpl-rig", parentId = "eq-root", slotId = "TacticalVest" },
                    new { _id = "rig-a", _tpl = "tpl-rig-a", parentId = "rig-1", slotId = "1" },
                    new { _id = "rig-1", _tpl = "tpl-rig-loop", parentId = "rig-a", slotId = "main" },
                    new { _id = "cyc-a", _tpl = "tpl-cyc-a", parentId = "cyc-b", slotId = "mod_a" },
                    new { _id = "cyc-b", _tpl = "tpl-cyc-b", parentId = "cyc-a", slotId = "mod_b" },
                    new { _id = "self-1", _tpl = "tpl-self", parentId = "self-1", slotId = "main" },
                    new { _id = "qr-item", _tpl = "tpl-task", parentId = "qr-root" },
                },
            },
        };

        var snapshot = new PmcLoadoutSnapshotExtractor().Extract(pocoPmc);

        var weapon = Assert.Single(snapshot.EquippedWeapons);
        Assert.Equal("SecondPrimaryWeapon", weapon.SlotId);
        Assert.Equal("tpl-m4", weapon.TemplateId);
        Assert.Equal("tpl-m4", weapon.Label);
        Assert.Equal(["tpl-wmod-a", "tpl-wmod-b"], weapon.AttachedMods.Select(static m => m.TemplateId));

        Assert.Equal(1, Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == "tpl-bp-a").Count);
        Assert.Equal(1, Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == "tpl-bp-b").Count);
        Assert.Equal(1, Assert.Single(snapshot.CarriedItems, static c => c.TemplateId == "tpl-rig-a").Count);
        Assert.DoesNotContain(snapshot.CarriedItems, static c => c.TemplateId == "tpl-rig-loop");

        var taskItem = Assert.Single(snapshot.TaskRaidItems);
        Assert.Equal("qr-item", taskItem.ItemId);
        Assert.Equal("tpl-task", taskItem.TemplateId);
        Assert.Equal("tpl-task", taskItem.Label);
        Assert.Empty(snapshot.TaskStashItems);
    }

    [Fact]
    public void ExtractorReturnsEmptySnapshotForNullMissingOrEmptyInventory()
    {
        var extractor = new PmcLoadoutSnapshotExtractor();

        var fromNull = extractor.Extract(null);
        Assert.Empty(fromNull.EquippedWeapons);
        Assert.Empty(fromNull.EquippedGear);
        Assert.Empty(fromNull.CarriedItems);
        Assert.Empty(fromNull.TaskRaidItems);
        Assert.Empty(fromNull.TaskStashItems);

        var fromEmpty = extractor.Extract(new PmcData
        {
            Inventory = new BotBaseInventory
            {
                Equipment = new MongoId(EquipmentId),
                Items = [],
            },
        });
        Assert.Empty(fromEmpty.EquippedWeapons);
        Assert.Empty(fromEmpty.EquippedGear);
        Assert.Empty(fromEmpty.CarriedItems);
        Assert.Empty(fromEmpty.TaskRaidItems);
        Assert.Empty(fromEmpty.TaskStashItems);
    }

    [Fact]
    public void LocalizeRaidConstraintsPopulatesExclusiveGroupLabels()
    {
        var (_, displayNameResolver) = CreateResolvers(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["tpl-wpn name"] = "Mosin",
            ["tpl-mod-in name"] = "PBS-1",
            ["tpl-mod-ex name"] = "PU 3.5x",
            ["tpl-mod-ex-dup name"] = "PU 3.5x",
            ["tpl-eq-in name"] = "Ushanka",
            ["tpl-eq-ex name"] = "PACA",
        });

        var raw = new TaskRaidConstraintsDto(
            DaytimeFrom: 22,
            DaytimeTo: 5,
            WeaponTpls: ["tpl-wpn"],
            WeaponModGroups: [["tpl-mod-in"]],
            EquipmentGroups: [["tpl-eq-in"]],
            WeaponModExclusiveGroups: [["tpl-mod-ex", "tpl-mod-ex-dup"], ["tpl-unknown-mod"]],
            EquipmentExclusiveGroups: [["tpl-eq-ex"], ["tpl-unknown-eq"]]);

        var localized = TaskIndexBuilder.LocalizeRaidConstraints(raw, displayNameResolver);
        Assert.NotNull(localized);
        Assert.Equal(["Mosin"], localized!.WeaponLabels);
        Assert.Equal([["PBS-1"]], localized.WeaponModGroupLabels);
        Assert.Equal([["Ushanka"]], localized.EquipmentGroupLabels);
        Assert.Equal([["PU 3.5x"], ["tpl-unknown-mod"]], localized.WeaponModExclusiveGroupLabels);
        Assert.Equal([["PACA"], ["tpl-unknown-eq"]], localized.EquipmentExclusiveGroupLabels);

        Assert.Same(raw, TaskIndexBuilder.LocalizeRaidConstraints(raw, displayNameResolver: null));

        var daytimeOnly = new TaskRaidConstraintsDto(DaytimeFrom: 22, DaytimeTo: 5);
        Assert.Same(daytimeOnly, TaskIndexBuilder.LocalizeRaidConstraints(daytimeOnly, displayNameResolver));
        Assert.Null(TaskIndexBuilder.LocalizeRaidConstraints(null, displayNameResolver));
    }

    [Fact]
    public void SnapshotProviderIncludesLoadoutAndPreservesSingletonToScopedDiCompatibility()
    {
        var extractorAttr = typeof(PmcLoadoutSnapshotExtractor).GetCustomAttribute<Injectable>();
        var resolverAttr = typeof(SptDisplayNameResolver).GetCustomAttribute<Injectable>();
        var providerAttr = typeof(ProfileRequiredItemInventorySnapshotProvider).GetCustomAttribute<Injectable>();
        Assert.NotNull(extractorAttr);
        Assert.NotNull(resolverAttr);
        Assert.NotNull(providerAttr);
        Assert.Equal(InjectionType.Singleton, extractorAttr!.InjectionType);
        Assert.Equal(InjectionType.Singleton, resolverAttr!.InjectionType);
        Assert.Equal(InjectionType.Scoped, providerAttr!.InjectionType);

        const string profileId = "333333333333333333333333";
        var (localeCatalog, displayNameResolver) = CreateResolvers(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{TplMosin} name"] = "Mosin",
            [$"{TplWatch} name"] = "Pocket Watch",
        });

        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "Nyx", Side = "Usec", Level = 12, Experience = 1000 },
            Inventory = new BotBaseInventory
            {
                Equipment = new MongoId(EquipmentId),
                QuestRaidItems = new MongoId(TaskRaidId),
                Items =
                [
                    MakeSptItem("620000000000000000000001", TplMosin, EquipmentId, "FirstPrimaryWeapon"),
                    MakeSptItem("620000000000000000000002", TplWatch, TaskRaidId, "main"),
                ],
            },
        };

        var tempDir = IOPath.Combine(IOPath.GetTempPath(), "nrc-loadout-e2e-" + Guid.NewGuid().ToString("N"));
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var rewardExtractor = new TaskIndexRewardExtractor(
                displayNameResolver,
                traderLocale,
                hideoutLocale,
                new SkillDisplayNameResolver(displayNameResolver));
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    TaskMapOverrideCatalog.CreateForTests(new TaskMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);
            var runtimeState = new TaskIndexRuntimeState();
            var builder = new TaskIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                taskVisibility: new TaskVisibilityStore(logger, IOPath.Combine(tempDir, "task-visibility.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                taskConfig: null!,
                objectiveMapAssigner: assigner,
                eventTaskCatalogFile: new EventTaskCatalogFileService(logger, new SptTaskConfigProvider(CreateEmptyTaskConfig())),
                mapLocale: mapLocale,
                traderLocale: traderLocale,
                taskAssortUnlockIndex: null!,
                taskServiceUnlockIndex: null!,
                hideoutLocale: hideoutLocale,
                taskProductionUnlockIndex: null!,
                taskSourceReader: null!,
                rewardExtractor: rewardExtractor,
                logger: logger,
                displayNameResolver: displayNameResolver);
            var buildPipeline = new TaskIndexBuildPipeline(runtimeState, builder, null!, logger);
            var warmupService = new TaskIndexWarmupService(runtimeState, buildPipeline, logger);
            var taskIndexProvider = new TaskIndexProvider(runtimeState, buildPipeline, warmupService);
            var tree = new TaskTreeIndexResponseDto("1.1.0", "idx-loadout", "2026-01-01T00:00:00Z", 1, new TaskTreeIndexStatsDto(0, 0, 0, 0), []);
            var indexDto = new TaskIndexResponseDto(
                ApiVersion: "1.1.0",
                IndexVersion: tree.IndexVersion,
                GeneratedAtUtc: tree.GeneratedAtUtc,
                BuildDurationMs: 0,
                Stats: new TaskIndexStatsDto(0, 0, 0),
                Tasks: []);
            runtimeState.StoreSuccessfulBuild(
                indexDto,
                contentHash: tree.IndexVersion,
                filterSignature: builder.GetCurrentFilterSignature());
            runtimeState.StoreTree(tree, tree.IndexVersion);

            var saveServer = new SaveServer(null!, [], null!, null!, null!, null!, TestLoggerFactory.Create<SaveServer>(), null!);
            saveServer.AddProfile(new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
                CharacterData = new Characters { PmcData = pmc },
            });
            var profileHelper = new ProfileHelper(TestLoggerFactory.Create<ProfileHelper>(), null!, null!, null!, saveServer, null!, new TimeUtil(), null!, null!);
            var selectionService = new ProfileSelectionService(profileHelper, new ActiveProfileTracker(null!), new SelectedProfileStore(logger));
            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
                Settings = null!,
                Qte = [],
            };

            var snapshotCache = new RaidBoardSnapshotCache();
            var snapshotProvider = new ProfileRequiredItemInventorySnapshotProvider(
                new SelectedPmcProfileResolver(selectionService),
                taskIndexProvider,
                new ProfileInventoryCounter(),
                new HideoutCatalogFileService(hideout, jsonUtil),
                snapshotCache,
                itemTemplateCatalog: null,
                jsonUtil: jsonUtil,
                displayNameResolver: displayNameResolver,
                loadoutExtractor: new PmcLoadoutSnapshotExtractor());

            var response = snapshotProvider.Build(profileId);
            Assert.NotNull(response.Loadout);
            var weapon = Assert.Single(response.Loadout!.EquippedWeapons);
            Assert.Equal("Mosin", weapon.Label);
            var raidItem = Assert.Single(response.Loadout.TaskRaidItems);
            Assert.Equal("Pocket Watch", raidItem.Label);

            var serialized = JsonSerializer.Serialize(response);
            Assert.Contains("\"loadout\":", serialized, StringComparison.Ordinal);

            // ItemsVersion invalidates across live profile mutations (weapon mod, carried item, TaskRaidItems)
            pmc.Inventory.Items!.Add(MakeSptItem("620000000000000000000003", TplMuzzle, "620000000000000000000001", "mod_muzzle"));
            snapshotCache.Clear();
            var afterWeaponMod = snapshotProvider.Build(profileId);
            Assert.NotEqual(response.ItemsVersion, afterWeaponMod.ItemsVersion);

            pmc.Inventory.Items.Add(MakeSptItem("620000000000000000000004", "557ffd194bdc2d28148b457f", EquipmentId, "Pockets"));
            pmc.Inventory.Items.Add(MakeSptItem("620000000000000000000005", TplSalewa, "620000000000000000000004", "pocket1"));
            snapshotCache.Clear();
            var afterCarried = snapshotProvider.Build(profileId);
            Assert.NotEqual(afterWeaponMod.ItemsVersion, afterCarried.ItemsVersion);

            pmc.Inventory.Items.RemoveAll(static item => item.Id == new MongoId("620000000000000000000002"));
            snapshotCache.Clear();
            var afterTaskRaid = snapshotProvider.Build(profileId);
            Assert.NotEqual(afterCarried.ItemsVersion, afterTaskRaid.ItemsVersion);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static SptItem MakeSptItem(
        string id,
        string tpl,
        string? parentId,
        string? slotId,
        int stack = 1,
        bool fir = false)
        => MakeSptItem(new MongoId(id), tpl, parentId, slotId, stack, fir);

    private static SptItem MakeSptItem(
        MongoId id,
        string tpl,
        string? parentId,
        string? slotId,
        int stack = 1,
        bool fir = false)
        => new()
        {
            Id = id,
            Template = new MongoId(tpl),
            ParentId = parentId,
            SlotId = slotId,
            Upd = new Upd
            {
                StackObjectsCount = stack,
                SpawnedInSession = fir,
            },
        };

    private static (SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNameResolver) CreateResolvers(
        Dictionary<string, string> globalLocale)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();
        var globalDict = new GlobalLocaleDictionary();
        foreach (var (key, value) in globalLocale)
        {
            globalDict[key] = value;
        }

        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new(() => globalDict, cacheValue: true),
            },
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                localeServiceLogger,
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }));
        var templates = new SptItemTemplateCatalog(new TemplateTable
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = [],
            CustomAchievements = [],
            LocationServices = null!,
            MainQuestNotes = [],
            MainQuests = null!,
            QuestChains = null!,
            VariableGroups = [],
            QuestVariables = [],
            SubtitleTracks = [],
            Tapes = [],
            Endings = null!,
            LeagueRanks = [],
        });
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNameResolver);
    }

    private static QuestConfig CreateEmptyTaskConfig()
        => new()
        {
            MailRedeemTimeHours = [],
            UsecOnlyQuests = [],
            BearOnlyQuests = [],
            ProfileBlacklist = [],
            ProfileWhitelist = [],
            WithheldQuests = [],
            HiddenVariableGates = [],
            RepeatableQuestTemplates = null!,
            ShowNonSeasonalEventQuests = false,
            EventQuests = [],
            RepeatableQuests = [],
            LocationIdMap = [],
        };
}
