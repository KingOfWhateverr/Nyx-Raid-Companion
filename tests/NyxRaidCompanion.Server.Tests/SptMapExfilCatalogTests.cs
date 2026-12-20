using System.Reflection;
using System.Text.Json;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptMapExfilCatalogTests
{
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";
    private const string PraporId = "54cb50c76803fa8b248b4571";

    [Fact]
    public void ExtractExfilsHandlesPaidVExCountsPveFallbackTrimmingEmptySlotLocaleAndNullSafety()
    {
        Assert.Empty(SptMapExfilCatalog.ExtractExfils(null, null, null));
        Assert.Empty(SptMapExfilCatalog.ExtractExfils(new LocationBase { Id = "bigmap", Exits = null!, SecretExits = null! }, null, null));

        var injectable = typeof(SptMapExfilCatalog).GetCustomAttribute<Injectable>();
        Assert.NotNull(injectable);
        Assert.Equal(InjectionType.Singleton, injectable.InjectionType);

        var locales = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{RoublesTpl} Name"] = "Roubles",
            [" V-ex_light"] = "Road to Military Base V-Ex",
            ["Dorms V-Ex"] = "Dorms V-Ex",
            ["EXFIL_vent"] = "Sewer Manhole",
            ["EXFIL_Item"] = "Bring {0}",
            ["EXFIL_tip_backpack"] = "Your backpack is too big",
            ["ZB-1011"] = "ZB-1011",
        };
        var (localeCatalog, displayNameResolver) = CreateLocalizationStack(locales);

        var locationBase = new LocationBase
        {
            Id = "lighthouse",
            Exits =
            [
                new Exit { Name = "   ", PassageRequirement = RequirementState.None },
                new Exit { Name = "ZB-1011", PassageRequirement = RequirementState.None, EligibleForPMC = true },
                new Exit
                {
                    Name = " V-Ex_light",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = $" {RoublesTpl} ",
                    Count = 5000,
                    CountPVE = null,
                    RequiredSlot = EquipmentSlots.FirstPrimaryWeapon,
                    RequirementTip = "EXFIL_Item",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    Name = "Dorms V-Ex",
                    PassageRequirement = RequirementState.None,
                    EligibleForPMC = true,
                },
                new Exit
                {
                    Name = "EXFIL_vent",
                    PassageRequirement = RequirementState.Empty,
                    RequiredSlot = EquipmentSlots.Backpack,
                    RequirementTip = "EXFIL_tip_backpack",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    Name = "Alpinist",
                    PassageRequirement = RequirementState.Reference,
                    Id = "Alpinist",
                    RequirementTip = "RAW_UNTRANSLATED_TIP",
                    EligibleForPMC = false,
                },
            ],
            SecretExits =
            [
                new Exit
                {
                    Name = "Dorms V-Ex",
                    PassageRequirement = RequirementState.TransferItem,
                    Id = RoublesTpl,
                    Count = 5000,
                    CountPVE = 7000,
                    RequirementTip = "EXFIL_Item",
                    EligibleForPMC = true,
                },
                new Exit
                {
                    Name = "customs_secret_voron_boat",
                    PassageRequirement = RequirementState.None,
                    Id = "675aaab74bca0b001d02f356",
                    Count = 1,
                    EligibleForPMC = true,
                },
            ],
        };

        var exfils = SptMapExfilCatalog.ExtractExfils(locationBase, localeCatalog, displayNameResolver);

        Assert.Equal(6, exfils.Count);

        // Non-None requirements sort first, sorted by DisplayName; None requirements sort after.
        Assert.Equal("Alpinist", exfils[0].ExitName);
        Assert.Equal("Reference", exfils[0].PassageRequirement);
        Assert.Null(exfils[0].RequiredItemTpl);
        Assert.Null(exfils[0].RequiredItemLabel);
        Assert.Null(exfils[0].RequiredItemCount);
        Assert.Equal("RAW_UNTRANSLATED_TIP", exfils[0].RequirementTip);
        Assert.False(exfils[0].EligibleForPmc);

        var dorms = exfils[1];
        Assert.Equal("Dorms V-Ex", dorms.ExitName);
        Assert.Equal("Dorms V-Ex", dorms.DisplayName);
        Assert.Equal("TransferItem", dorms.PassageRequirement);
        Assert.Equal(RoublesTpl, dorms.RequiredItemTpl);
        Assert.Equal("Roubles", dorms.RequiredItemLabel);
        Assert.Equal(5000, dorms.RequiredItemCount);

        var lightVEx = exfils[2];
        Assert.Equal("V-Ex_light", lightVEx.ExitName);
        Assert.Equal("Road to Military Base V-Ex", lightVEx.DisplayName);
        Assert.Equal("TransferItem", lightVEx.PassageRequirement);
        Assert.Equal(RoublesTpl, lightVEx.RequiredItemTpl);
        Assert.Equal("Roubles", lightVEx.RequiredItemLabel);
        Assert.Equal(5000, lightVEx.RequiredItemCount);
        Assert.Equal("Bring Roubles", lightVEx.RequirementTip);
        Assert.True(lightVEx.EligibleForPmc);

        var vent = exfils[3];
        Assert.Equal("EXFIL_vent", vent.ExitName);
        Assert.Equal("Sewer Manhole", vent.DisplayName);
        Assert.Equal("Empty", vent.PassageRequirement);
        Assert.Equal("Backpack", vent.RequiredSlot);
        Assert.Equal("Your backpack is too big", vent.RequirementTip);
        Assert.Null(vent.RequiredItemTpl);

        Assert.Equal("customs_secret_voron_boat", exfils[4].ExitName);
        Assert.Equal("None", exfils[4].PassageRequirement);
        Assert.Null(exfils[4].RequiredItemTpl);

        Assert.Equal("ZB-1011", exfils[5].ExitName);
        Assert.Equal("None", exfils[5].PassageRequirement);
    }

    [Fact]
    public void DuplicateExfilsRetainEachItemAndEquipmentRequirement()
    {
        const string paracord = "5c12688486f77426843c7d32";
        const string redRebel = "5c0126f40db834002a125382";
        var map = new LocationBase
        {
            Id = "woods",
            Exits =
            [
                new Exit { Name = "Cliff", PassageRequirement = RequirementState.Empty, RequiredSlot = EquipmentSlots.Backpack },
                new Exit { Name = "CLIFF", PassageRequirement = RequirementState.HasItem, Id = paracord, RequirementTip = "Bring rope" },
                new Exit { Name = "Cliff", PassageRequirement = RequirementState.WearsItem, Id = redRebel, RequiredSlot = EquipmentSlots.Scabbard },
            ],
            SecretExits = [new Exit { Name = "Boat", PassageRequirement = RequirementState.SecretTransferItem, Id = paracord, Count = 2 }],
        };

        var exfils = SptMapExfilCatalog.ExtractExfils(map, null, null);
        var cliff = Assert.Single(exfils, static exfil => exfil.ExitName.Equals("Cliff", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(paracord, cliff.RequiredItemTpl);
        Assert.Equal("Backpack", cliff.RequiredSlot);
        Assert.Equal("Bring rope", cliff.RequirementTip);
        Assert.Equal(3, cliff.Requirements!.Count);
        Assert.Contains(cliff.Requirements, static requirement => requirement.PassageRequirement == "WearsItem"
            && requirement.RequiredItemTpl == redRebel && requirement.RequiredSlot == "Scabbard");
        var boat = Assert.Single(exfils, static exfil => exfil.ExitName == "Boat");
        Assert.Equal(paracord, boat.RequiredItemTpl);
        Assert.Equal(2, boat.RequiredItemCount);
    }

    [Fact]
    public void GetExfilsForMapResolvesCanonicalIdsSandboxHighFallbackAndPopulatesMetaPayload()
    {
        var locales = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{RoublesTpl} Name"] = "Roubles",
            ["Sandbox_VExit"] = "Police Cordon V-Ex",
            ["Gate 3"] = "Gate 3",
            ["EXFIL_Item"] = "Bring {0}",
        };
        var (localeCatalog, displayNameResolver) = CreateLocalizationStack(locales);

        var locationTable = CreateLocationTable(
            sandbox: new Location(),
            sandboxHigh: new Location
            {
                Base = new LocationBase
                {
                    Id = "sandbox_high",
                    Exits =
                    [
                        new Exit
                        {
                            Name = "Sandbox_VExit",
                            PassageRequirement = RequirementState.TransferItem,
                            Id = RoublesTpl,
                            Count = 5000,
                            RequirementTip = "EXFIL_Item",
                            EligibleForPMC = true,
                        },
                    ],
                },
            },
            factory4Day: new Location
            {
                Base = new LocationBase
                {
                    Id = "factory4_day",
                    Exits = [new Exit { Name = "Gate 3", PassageRequirement = RequirementState.None }],
                },
            });

        var catalog = new SptMapExfilCatalog(locationTable, localeCatalog, displayNameResolver);

        var sandboxExfils = catalog.GetExfilsForMap("sandbox");
        var sandboxExfil = Assert.Single(sandboxExfils);
        Assert.Equal("Sandbox_VExit", sandboxExfil.ExitName);
        Assert.Equal("Police Cordon V-Ex", sandboxExfil.DisplayName);
        Assert.Equal("Roubles", sandboxExfil.RequiredItemLabel);
        Assert.Equal(5000, sandboxExfil.RequiredItemCount);

        var factoryExfil = Assert.Single(catalog.GetExfilsForMap("factory4_day"));
        Assert.Equal("Gate 3", factoryExfil.ExitName);

        Assert.Empty(catalog.GetExfilsForMap(null));
        Assert.Empty(catalog.GetExfilsForMap("unknown_map"));

        var tradersTable = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };
        var tree = new TaskTreeIndexResponseDto(
            ApiVersion: "1.1.0",
            IndexVersion: "idx-exfils",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new TaskTreeIndexStatsDto(1, 0, 0, 0),
            Traders: [new TaskTreeTraderDto(PraporId, "Prapor", [])]);

        var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
            "0.1.0",
            tree,
            new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null),
            new MapLocaleResolver(localeCatalog),
            new TraderLocaleResolver(localeCatalog),
            new TraderAvatarResolver(tradersTable, new ImageRouterService(), new FileUtil()),
            displayNameResolver,
            progressionMetadata: null,
            mapExfilCatalog: catalog);

        var json = JsonSerializer.Serialize(payload, RaidBoardEndpointUtilities.JsonOptions);
        using var doc = JsonDocument.Parse(json);
        var mapsById = doc.RootElement
            .GetProperty("maps")
            .EnumerateArray()
            .ToDictionary(static m => m.GetProperty("mapId").GetString()!, static m => m, StringComparer.OrdinalIgnoreCase);

        var sandboxMetaExfils = mapsById["sandbox"].GetProperty("exfils").EnumerateArray().ToArray();
        var metaSandboxExfil = Assert.Single(sandboxMetaExfils);
        Assert.Equal("Sandbox_VExit", metaSandboxExfil.GetProperty("exitName").GetString());
        Assert.Equal("Police Cordon V-Ex", metaSandboxExfil.GetProperty("displayName").GetString());

        Assert.Empty(mapsById[MapConstants.AnyLocationId].GetProperty("exfils").EnumerateArray());
    }

    private static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames) CreateLocalizationStack(
        IReadOnlyDictionary<string, string> englishEntries)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();
        var dict = new GlobalLocaleDictionary();
        foreach (var (k, v) in englishEntries)
        {
            dict[k] = v;
        }

        var localeTable = new LocaleTable
        {
            Global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true),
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
        });
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNames = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(new TradersTable())),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNames);
    }

    private static LocationTable CreateLocationTable(
        Location? sandbox = null,
        Location? sandboxHigh = null,
        Location? factory4Day = null)
        => new()
        {
            Bigmap = new Location(),
            Develop = new Location(),
            Factory4Day = factory4Day ?? new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = sandbox ?? new Location(),
            SandboxHigh = sandboxHigh ?? new Location(),
            Base = new LocationsBase { Paths = [] },
        };
}
