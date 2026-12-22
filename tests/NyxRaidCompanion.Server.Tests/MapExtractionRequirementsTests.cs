using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Maps;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.MapFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class MapExtractionRequirementsTests
{
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string ParacordTpl = "5c12688486f77426843c7d32";
    private const string RedRebelTpl = "5c0126f40db834002a125382";

    [Fact]
    public void MapExfilCatalogExpandsAlpinistReferenceCollectsNestedRequirementTplsAndSuppressesPaidCarWeaponSlot()
    {
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{ParacordTpl} Name"] = "Paracord",
            [$"{RedRebelTpl} Name"] = "Red Rebel ice pick",
            [$"{RoublesTpl} Name"] = "Roubles",
            ["EXFIL_tip_armor"] = "Remove your body armor",
        });

        var globalTable = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RequirementReferences = new RequirementReferences
                {
                    Alpinists =
                    [
                        new Alpinist
                        {
                            Requirement = "HasItem",
                            Id = ParacordTpl,
                            Count = 1,
                        },
                        new Alpinist
                        {
                            Requirement = "WearsItem",
                            Id = RedRebelTpl,
                            Count = 1,
                            RequiredSlot = "Scabbard",
                        },
                        new Alpinist
                        {
                            Requirement = "Empty",
                            RequiredSlot = "ArmorVest",
                            RequirementTip = "EXFIL_tip_armor",
                        },
                    ],
                },
            },
        };

        var woodsLocation = new Location
        {
            Base = Activator.CreateInstance<LocationBase>() with
            {
                Id = "woods",
                Exits =
                [
                    new Exit
                    {
                        ExfiltrationTime = default!,
                        Name = "Mountain Stash Cliff",
                        PassageRequirement = RequirementState.Reference,
                        Id = "Alpinist",
                        EligibleForPMC = true,
                    },
                    new Exit
                    {
                        ExfiltrationTime = default!,
                        Name = "South V-Ex",
                        PassageRequirement = RequirementState.TransferItem,
                        Id = RoublesTpl,
                        Count = 5000,
                        RequiredSlot = EquipmentSlots.FirstPrimaryWeapon,
                        EligibleForPMC = true,
                    },
                ],
            },
        };

        var locationTable = CreateLocationTable(woods: woodsLocation);
        var exfilCatalog = new SptMapExfilCatalog(locationTable, localeCatalog, displayNames, globalTable);
        var woodsExfils = exfilCatalog.GetExfilsForMap("woods");

        Assert.Equal(2, woodsExfils.Count);

        // Reference -> Alpinist expands from GlobalTable into Paracord + Red Rebel + Empty ArmorVest.
        var alpinistExfil = Assert.Single(woodsExfils, static e => e.ExitName == "Mountain Stash Cliff");
        Assert.NotNull(alpinistExfil.Requirements);
        Assert.Equal(3, alpinistExfil.Requirements!.Count);
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "HasItem"
                && r.RequiredItemTpl == ParacordTpl
                && r.RequiredItemLabel == "Paracord"
                && r.RequiredItemCount == 1);
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "WearsItem"
                && r.RequiredItemTpl == RedRebelTpl
                && r.RequiredItemLabel == "Red Rebel ice pick"
                && r.RequiredSlot == "Scabbard");
        Assert.Contains(
            alpinistExfil.Requirements,
            static r => r.PassageRequirement == "Empty"
                && r.RequiredItemTpl is null
                && r.RequiredSlot == "ArmorVest"
                && r.RequirementTip == "Remove your body armor");

        // TransferItem paid car extract suppresses bogus RequiredSlot = "FirstPrimaryWeapon".
        var carExfil = Assert.Single(woodsExfils, static e => e.ExitName == "South V-Ex");
        Assert.Equal("TransferItem", carExfil.PassageRequirement);
        Assert.Equal(RoublesTpl, carExfil.RequiredItemTpl);
        Assert.Equal(5000, carExfil.RequiredItemCount);
        Assert.Null(carExfil.RequiredSlot);

        // AddExfilTemplateIds collects nested exfil.Requirements[*].RequiredItemTpl.
        var trackedTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ProfileRequiredItemInventorySnapshotProvider.AddExfilTemplateIds(
            trackedTpls,
            CreateEmptyTree("idx-exfils"),
            exfilCatalog);
        Assert.Contains(ParacordTpl, trackedTpls);
        Assert.Contains(RedRebelTpl, trackedTpls);
        Assert.Contains(RoublesTpl, trackedTpls);
    }

    [Fact]
    public void MapExfilCatalogHandlesCooperateTipsHardcodedSuppressionInterpolationEmptyAlpinistAndCountPrecedence()
    {
        // EXFIL_Cooperate -> EXFIL_Cooperate_PMC, suppress "TIP IS HARDCODED", suppress "Free Exit" on None,
        // suppress stale EXFIL_Cooperate on TransferItem, interpolate "{0}", empty Alpinists -> None, prefer Count over CountPVE.
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{RoublesTpl} Name"] = "Roubles",
            ["EXFIL_Cooperate_PMC"] = "Cooperate with a Scav",
            ["EXFIL_NEED_ITEM"] = "Need item: {0}",
        });

        var emptyAlpinistGlobals = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RequirementReferences = new RequirementReferences
                {
                    Alpinists = [],
                },
            },
        };

        var locationBase = Activator.CreateInstance<LocationBase>() with
        {
            Id = "reserve",
            Exits =
            [
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Scav Lands",
                    PassageRequirement = RequirementState.ScavCooperation,
                    RequirementTip = "EXFIL_Cooperate",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Hardcoded Tip Exit",
                    PassageRequirement = RequirementState.WorldEvent,
                    RequirementTip = "TIP IS HARDCODED",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Id = default!,
                    Name = "Free Exit Gate",
                    PassageRequirement = RequirementState.None,
                    RequirementTip = "Free Exit",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Paid Car Stale Tip",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = RoublesTpl,
                    Count = 1000,
                    CountPVE = 5000,
                    RequirementTip = "EXFIL_Cooperate",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Item Tip Exit",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = RoublesTpl,
                    Count = 2500,
                    RequirementTip = "EXFIL_NEED_ITEM",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    ExfiltrationTime = default!,
                    Name = "Cliff Descent",
                    PassageRequirement = RequirementState.Reference,
                    Id = "Alpinist",
                    EligibleForPMC = true,
                },
            ],
        };

        var exfils = SptMapExfilCatalog.ExtractExfils(locationBase, localeCatalog, displayNames, emptyAlpinistGlobals);
        var byName = exfils.ToDictionary(static e => e.ExitName, StringComparer.OrdinalIgnoreCase);

        Assert.Equal("Cooperate with a Scav", byName["Scav Lands"].RequirementTip);
        Assert.Null(byName["Hardcoded Tip Exit"].RequirementTip);
        Assert.Null(byName["Free Exit Gate"].RequirementTip);

        var paidCar = byName["Paid Car Stale Tip"];
        Assert.Equal(1000, paidCar.RequiredItemCount);
        Assert.Null(paidCar.RequirementTip);

        Assert.Equal("Need item: Roubles", byName["Item Tip Exit"].RequirementTip);

        var cliff = byName["Cliff Descent"];
        Assert.Equal("None", cliff.PassageRequirement);
        Assert.Null(cliff.Requirements);
    }
}
