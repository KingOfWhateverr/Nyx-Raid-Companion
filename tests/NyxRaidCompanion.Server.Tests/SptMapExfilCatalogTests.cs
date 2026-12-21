using System.Reflection;
using System.Runtime.CompilerServices;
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
        Assert.Empty(SptMapExfilCatalog.ExtractExfils(CreateLocationBase("bigmap"), null, null));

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

        var locationBase = CreateLocationBase(
            "lighthouse",
            exits:
            [
                CreateExit("   ", RequirementState.None),
                CreateExit("ZB-1011", RequirementState.None, eligibleForPmc: true),
                CreateExit(
                    " V-Ex_light",
                    RequirementState.TransferItem,
                    id: $" {RoublesTpl} ",
                    count: 5000,
                    countPve: null,
                    requiredSlot: EquipmentSlots.FirstPrimaryWeapon,
                    requirementTip: "EXFIL_Item",
                    eligibleForPmc: true),
                CreateExit("Dorms V-Ex", RequirementState.None, eligibleForPmc: true),
                CreateExit(
                    "EXFIL_vent",
                    RequirementState.Empty,
                    requiredSlot: EquipmentSlots.Backpack,
                    requirementTip: "EXFIL_tip_backpack",
                    eligibleForPmc: true),
                CreateExit(
                    "Alpinist",
                    RequirementState.Reference,
                    id: "Alpinist",
                    requirementTip: "RAW_UNTRANSLATED_TIP",
                    eligibleForPmc: false),
            ],
            secretExits:
            [
                CreateExit(
                    "Dorms V-Ex",
                    RequirementState.TransferItem,
                    id: RoublesTpl,
                    count: 5000,
                    countPve: 7000,
                    requirementTip: "EXFIL_Item",
                    eligibleForPmc: true),
                CreateExit(
                    "customs_secret_voron_boat",
                    RequirementState.None,
                    id: "675aaab74bca0b001d02f356",
                    count: 1,
                    eligibleForPmc: true),
            ]);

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
        var map = System.Activator.CreateInstance<LocationBase>() with
        {
            Id = "woods",
            Exits =
            [
                new Exit { ExfiltrationTime = default!, Id = default!, Name = "Cliff", PassageRequirement = RequirementState.Empty, RequiredSlot = EquipmentSlots.Backpack },
                new Exit { ExfiltrationTime = default!, Name = "CLIFF", PassageRequirement = RequirementState.HasItem, Id = paracord, RequirementTip = "Bring rope" },
                new Exit { ExfiltrationTime = default!, Name = "Cliff", PassageRequirement = RequirementState.WearsItem, Id = redRebel, RequiredSlot = EquipmentSlots.Scabbard },
            ],
            SecretExits = [new Exit { ExfiltrationTime = default!, Name = "Boat", PassageRequirement = RequirementState.SecretTransferItem, Id = paracord, Count = 2 }],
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
                Base = CreateLocationBase(
                    "sandbox_high",
                    exits:
                    [
                        CreateExit(
                            "Sandbox_VExit",
                            RequirementState.TransferItem,
                            id: RoublesTpl,
                            count: 5000,
                            requirementTip: "EXFIL_Item",
                            eligibleForPmc: true),
                    ]),
            },
            factory4Day: new Location
            {
                Base = CreateLocationBase(
                    "factory4_day",
                    exits: [CreateExit("Gate 3", RequirementState.None)]),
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
        var templateTable = (TemplateTable)RuntimeHelpers.GetUninitializedObject(typeof(TemplateTable));
        typeof(TemplateTable).GetProperty(nameof(TemplateTable.Items))!.SetValue(
            templateTable,
            new Dictionary<MongoId, TemplateItem>());
        var templates = new SptItemTemplateCatalog(templateTable);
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

    [Fact]
    public void TransitsCanonicalizeDestinationsAndPreserveOrdinaryExits()
    {
        var source = CreateLocationBase("woods", [CreateExit("North", RequirementState.None)]);
        static Transit CreateTransit(string name, string location) => new()
        {
            Name = name,
            Location = location,
            ActivateAfterSeconds = 60,
            IsActive = true,
            Conditions = "",
            Description = "",
            Id = 1,
            Target = "",
            Time = 20
        };
        source.Transits = [CreateTransit("North", "sandbox"), CreateTransit("Lab", "laboratory_dark"), CreateTransit("Lab", "laboratory")];
        var exits = SptMapExfilCatalog.ExtractExfils(source, null, null);
        Assert.Equal(2, exits.Count);
        var transit = Assert.Single(exits, e => e.IsTransit);
        Assert.True(transit.EligibleForPmc);
        Assert.Equal("laboratory", transit.TargetMapId);
        Assert.Equal("Transit to The Lab", transit.DisplayName);
    }

    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("jpg", "image/jpeg")]
    [InlineData("webp", "image/webp")]
    public void MapBannersUseTableFileAndMimeType(string extension, string mime)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var location = CreateLocationBase("Icebreaker");
            var table = CreateLocationTable(icebreaker: new Location { Base = location });
            var file = $"dynamic.{extension}";
            location.Banners = [new Banner { Id = "image", Picture = new Pic { Path = $"banners/{file}" } }];
            var path = System.IO.Path.Combine(root.CreateSubdirectory("images/banners").FullName, file);
            File.WriteAllBytes(path, [1]);
            Assert.True(RaidBoardUiMetadataHelper.TryResolveMapBannerAsset("icebreaker", out var asset, table, root.FullName));
            Assert.Equal(path, asset!.FilePath);
            Assert.Equal(mime, asset.ContentType);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void BossesCollapseRolesAndExcludeEventSpawns()
    {
        var source = CreateLocationBase("Lighthouse");
        source.BossLocationSpawn = [
            new BossLocationSpawn { BossName = "exUsec", BossChance = 30 },
            new BossLocationSpawn { BossName = "exUsecFree", BossChance = 90 },
            new BossLocationSpawn { BossName = "blackDivision", BossChance = 20 },
            new BossLocationSpawn { BossName = "pmcBotBlackDiv", BossChance = 50 }
        ];
        var variant = CreateLocationBase("factory_event");
        variant.BossLocationSpawn = [new BossLocationSpawn { BossName = "bossKillaAgro", BossChance = 100 }];
        var table = CreateLocationTable(lighthouse: new Location { Base = source }, factoryEvent: new Location { Base = variant });
        var bosses = Assert.Single(new SptMapBossCatalog(table).GetBossSpawnsByMap());
        Assert.Equal("lighthouse", bosses.Key);
        Assert.Equal(["Rogues", "Black Division"], bosses.Value.Select(x => x.DisplayName));
        Assert.Equal([90, 50], bosses.Value.Select(x => x.SpawnChance));
    }

    private static LocationBase CreateLocationBase(
        string id,
        IEnumerable<Exit>? exits = null,
        List<Exit>? secretExits = null)
    {
        var locationBase = (LocationBase)RuntimeHelpers.GetUninitializedObject(typeof(LocationBase));
        locationBase.Id = id;
        locationBase.Exits = exits!;
        locationBase.SecretExits = secretExits!;
        return locationBase;
    }

    private static Exit CreateExit(
        string name,
        RequirementState passageRequirement,
        string? id = null,
        int? count = null,
        int? countPve = null,
        EquipmentSlots? requiredSlot = null,
        string? requirementTip = null,
        bool? eligibleForPmc = null)
    {
        var exit = (Exit)RuntimeHelpers.GetUninitializedObject(typeof(Exit));
        exit.Name = name;
        exit.PassageRequirement = passageRequirement;
        exit.Id = id!;
        exit.Count = count;
        exit.CountPVE = countPve;
        exit.RequiredSlot = requiredSlot;
        exit.RequirementTip = requirementTip!;
        exit.EligibleForPMC = eligibleForPmc;
        return exit;
    }

    private static LocationTable CreateLocationTable(
        Location? sandbox = null,
        Location? sandboxHigh = null,
        Location? factory4Day = null, Location? icebreaker = null, Location? lighthouse = null, Location? factoryEvent = null)
        => new()
        {
            Bigmap = new Location(),
            Develop = new Location(),
            Factory4Day = factory4Day ?? new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = lighthouse ?? new Location(),
            Lighthouse2 = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = sandbox ?? new Location(),
            SandboxHigh = sandboxHigh ?? new Location(),
            SandboxStart = new Location(),
            Icebreaker = icebreaker ?? new Location(),
            FactoryEvent = factoryEvent ?? new Location(),
            Base = new LocationsBase { Paths = [] },
        };
}
