using System.Reflection;
using System.Runtime.CompilerServices;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class MapSignalAndOverrideTests
{
    private const string QuestItemTpl = "5939e5a786f77461f11c0098";
    private const string RegularItemTpl = "54491c4f4bdc2db1078b4568";

    [Fact]
    public void LocationSignalCatalogFiltersNonPlayableMapsZeroChanceBossesZeroEscortsAndNonQuestLoot()
    {
        var locationTable = CreateLocationTable(new Location
        {
            Base = CreateLocationBase(
                id: "bigmap",
                exits: [CreateExit("ZB-1011")],
                secretExits: [CreateExit("SmugglerSecret")],
                bossSpawns:
                [
                    new BossLocationSpawn
                    {
                        BossName = "bossBully",
                        BossChance = 35,
                        BossEscortType = "followerBully",
                        BossEscortAmount = "4",
                        Supports = [new BossSupport { BossEscortType = "followerGluharScout", BossEscortAmount = "0" }]
                    },
                    new BossLocationSpawn
                    {
                        BossName = "bossKnight",
                        BossChance = 15,
                        BossEscortType = "exUsec",
                        BossEscortAmount = "2",
                        Supports = [new BossSupport { BossEscortType = "followerBigPipe", BossEscortAmount = "1" }]
                    },
                    new BossLocationSpawn { BossName = "assault", BossChance = 100 },
                    new BossLocationSpawn { BossName = "gifter", BossChance = 0 }
                ]),
            AllExtracts = [CreateAllExtractsExit("Dormitory V-Ex")],
            LooseLoot = new LazyLoad<LooseLoot>(() => new LooseLoot
            {
                Spawnpoints =
                [
                    new Spawnpoint
                    {
                        Template = CreateSpawnpointTemplate(
                            [new SptLootItem { Id = new MongoId("aaaaaaaaaaaaaaaaaaaaaaaa"), Template = new MongoId(RegularItemTpl) }])
                    }
                ],
                SpawnpointsForced =
                [
                    new Spawnpoint
                    {
                        Template = CreateSpawnpointTemplate(
                            [new SptLootItem { Id = new MongoId("bbbbbbbbbbbbbbbbbbbbbbbb"), Template = new MongoId(QuestItemTpl) }])
                    }
                ]
            }, cacheValue: true)
        },
        develop: new Location
        {
            Base = CreateLocationBase(
                id: "develop",
                exits: [CreateExit("DevExit")],
                bossSpawns: [new BossLocationSpawn { BossName = "bossKilla", BossChance = 100 }])
        });

        var catalog = SptLocationMapSignalCatalog.CreateFromLocationTableForTests(
            locationTable,
            tpl => string.Equals(tpl, QuestItemTpl, StringComparison.OrdinalIgnoreCase));

        Assert.True(catalog.TryGetMapsForExtract("ZB-1011", out var zbMaps));
        Assert.Equal(["bigmap"], zbMaps);
        Assert.True(catalog.TryGetMapsForExtract("SmugglerSecret", out var secretMaps));
        Assert.Equal(["bigmap"], secretMaps);
        Assert.True(catalog.TryGetMapsForExtract("Dormitory V-Ex", out var vExMaps));
        Assert.Equal(["bigmap"], vExMaps);
        Assert.False(catalog.TryGetMapsForExtract("DevExit", out _));

        Assert.True(catalog.TryGetMapsForBossRole("bossBully", out var bullyMaps));
        Assert.Equal(["bigmap"], bullyMaps);
        Assert.True(catalog.TryGetMapsForBossRole("followerBully", out var followerMaps));
        Assert.Equal(["bigmap"], followerMaps);
        Assert.True(catalog.TryGetMapsForBossRole("followerBigPipe", out var pipeMaps));
        Assert.Equal(["bigmap"], pipeMaps);
        Assert.False(catalog.TryGetMapsForBossRole("followerGluharScout", out _));
        Assert.False(catalog.TryGetMapsForBossRole("exUsec", out _));
        Assert.False(catalog.TryGetMapsForBossRole("assault", out _));
        Assert.False(catalog.TryGetMapsForBossRole("gifter", out _));
        Assert.False(catalog.TryGetMapsForBossRole("bossKilla", out _));

        Assert.True(catalog.TryGetMapsForQuestItemTpl(QuestItemTpl, out var questItemMaps));
        Assert.Equal(["bigmap"], questItemMaps);
        Assert.False(catalog.TryGetMapsForQuestItemTpl(RegularItemTpl, out _));
    }

    [Fact]
    public void ShippedQuestMapOverridesAssetLoadsAndResolvesKnownEntries()
    {
        var logger = DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, NoopLoggerProxy>();
        var catalog = new QuestMapOverrideCatalog(logger);

        Assert.True(catalog.TryResolveToken("tadeush_bmp2_area_mark_12", out var reserveMaps));
        Assert.Equal(["rezervbase"], reserveMaps);

        Assert.True(catalog.TryResolveScoped(
            "686404d348e7bb4146002cac",
            "686407ff1250f86c92d09ad7",
            out var shorelineMaps));
        Assert.Equal(["shoreline"], shorelineMaps);
    }

    [Fact]
    public void ObjectiveMapAssignerAppliesOverridesLiveSignalsNarrowingAndExplicitLocationPrecedence()
    {
        var overrides = QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto
        {
            Version = 1,
            ScopedOverrides = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["q-scoped:c-scoped"] = ["Streets of Tarkov"]
            },
            TokenOverrides = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["custom_zone_token"] = ["Customs"]
            }
        });

        var signals = SptLocationMapSignalCatalog.CreateForTests(
            extractToMaps: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Gate 3"] = ["factory4_day", "factory4_night"]
            },
            bossRoleToMaps: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["bossTagilla"] = ["factory4_day", "factory4_night", "labyrinth"]
            },
            questItemTplToMaps: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [QuestItemTpl] = ["bigmap", "shoreline"]
            });

        var localeCatalog = CreateLocaleCatalog();
        var mapLocale = new MapLocaleResolver(localeCatalog);
        var tables = new ObjectiveMapTables(overrides, signals, mapLocale);
        var assigner = new ObjectiveMapAssigner(tables, mapLocale);

        // Step 1: HandoverItem stays HandIn even with concrete dbLocation.
        var handIn = assigner.ResolveMap(
            "q1",
            CreateLeaf("c-handin", "HandoverItem"),
            dbLocation: "bigmap");
        Assert.Equal("hand_in", handIn.Id);

        // Step 2: CounterCreator comma Location strips non-playable "develop".
        var reserveOnly = assigner.ResolveMap(
            "q2",
            CreateLeaf("c-kills", "Kills", locationId: "RezervBase,develop"),
            dbLocation: "any");
        Assert.Equal("rezervbase", reserveOnly.Id);
        Assert.Equal(MapSource.LocationId, reserveOnly.Source);

        // Step 3: Scoped override resolves generic/tokenless VisitPlace condition.
        var scoped = assigner.ResolveMap(
            "q-scoped",
            CreateLeaf("c-scoped", "VisitPlace", target: "1"),
            dbLocation: "any");
        Assert.Equal("tarkovstreets", scoped.Id);
        Assert.Equal(MapSource.ZoneId, scoped.Source);

        // Step 3: Token override resolves token cleanly.
        var tokenResolved = assigner.ResolveMap(
            "q3",
            CreateLeaf("c-place", "LeaveItemAtLocation", zoneId: "  custom_zone_token "),
            dbLocation: "any");
        Assert.Equal("bigmap", tokenResolved.Id);

        // Step 4: Multi-map quest-item LooseLoot signal narrows using concrete dbLocation.
        var narrowedItem = assigner.ResolveMap(
            "q-chem1",
            CreateLeaf("c-find", "FindItem", requiredItems:
            [
                new QuestItemRequirementDto([QuestItemTpl], null, 1, false, "Exact", IsQuestItem: true)
            ]),
            dbLocation: "bigmap");
        Assert.Equal("bigmap", narrowedItem.Id);
        Assert.Equal(MapSource.ZoneId, narrowedItem.Source);

        // Step 4 on "any" quest retains multi-map LooseLoot candidates.
        var unnarrowedItem = assigner.ResolveMap(
            "q-loose",
            CreateLeaf("c-find2", "FindItem", requiredItems:
            [
                new QuestItemRequirementDto([QuestItemTpl], null, 1, false, "Exact", IsQuestItem: true)
            ]),
            dbLocation: "any");
        Assert.Equal(MapSource.MultipleMaps, unnarrowedItem.Source);
        Assert.Equal(["bigmap", "shoreline"], unnarrowedItem.Ids);

        // Step 4: Boss signal narrows using concrete dbLocation.
        var narrowedBoss = assigner.ResolveMap(
            "q-tagilla",
            CreateLeaf("c-boss", "Kills", botRoles: ["bossTagilla"]),
            dbLocation: "factory4_day");
        Assert.Equal("factory4_day", narrowedBoss.Id);

        // Step 4: Extract signal narrows using concrete dbLocation.
        var narrowedExtract = assigner.ResolveMap(
            "q-extract",
            CreateLeaf("c-exit", "ExitName", exitName: "Gate 3"),
            dbLocation: "factory4_day");
        Assert.Equal("factory4_day", narrowedExtract.Id);
        Assert.Equal(MapSource.ExitName, narrowedExtract.Source);

        // Step 5: Concrete dbLocation catches unresolved zone when "any" overrides/signals do not match.
        var dbFallback = assigner.ResolveMap(
            "q-fallback",
            CreateLeaf("c-unknown-zone", "VisitPlace", target: "unknown_customs_spot"),
            dbLocation: "bigmap");
        Assert.Equal("bigmap", dbFallback.Id);
        Assert.Equal(MapSource.LocationId, dbFallback.Source);

        // Step 7: TryResolveLocaleHint handles single match, multi-map ambiguity, and exclusions.
        var flareHint = assigner.TryResolveLocaleHint("Launch a yellow signal flare at the pier on Lighthouse");
        Assert.Equal("lighthouse", flareHint?.Id);
        Assert.Equal(MapSource.LocaleHint, flareHint?.Source);
        Assert.Null(assigner.TryResolveLocaleHint("Eliminate PMCs on any location (excluding Factory)"));
        Assert.Null(assigner.TryResolveLocaleHint("Transit from Woods to Lighthouse"));
    }

    private static QuestIndexObjectiveLeafDto CreateLeaf(
        string conditionId,
        string conditionType,
        string? zoneId = null,
        string? locationId = null,
        string? target = null,
        string? exitName = null,
        IReadOnlyList<string>? botRoles = null,
        IReadOnlyList<QuestItemRequirementDto>? requiredItems = null)
        => new(
            ObjectiveId: $"q:{conditionId}",
            ConditionId: conditionId,
            ConditionGuid: null,
            MissingConditionGuid: false,
            ConditionType: conditionType,
            Depth: 0,
            Path: "root[0]",
            ZoneId: zoneId,
            LocationId: locationId,
            Target: target,
            ExitName: exitName,
            BotRoles: botRoles,
            RequiredItems: requiredItems);

    private static LocationBase CreateLocationBase(
        string id,
        IEnumerable<Exit>? exits = null,
        List<Exit>? secretExits = null,
        List<BossLocationSpawn>? bossSpawns = null)
    {
        var locationBase = (LocationBase)RuntimeHelpers.GetUninitializedObject(typeof(LocationBase));
        locationBase.Id = id;
        locationBase.Exits = exits ?? [];
        locationBase.SecretExits = secretExits ?? [];
        locationBase.BossLocationSpawn = bossSpawns ?? [];
        return locationBase;
    }

    private static Exit CreateExit(string name)
    {
        var exit = (Exit)RuntimeHelpers.GetUninitializedObject(typeof(Exit));
        exit.Name = name;
        return exit;
    }

    private static AllExtractsExit CreateAllExtractsExit(string name)
    {
        var exit = (AllExtractsExit)RuntimeHelpers.GetUninitializedObject(typeof(AllExtractsExit));
        exit.Name = name;
        return exit;
    }

    private static SpawnpointTemplate CreateSpawnpointTemplate(IEnumerable<SptLootItem> items)
    {
        var template = (SpawnpointTemplate)RuntimeHelpers.GetUninitializedObject(typeof(SpawnpointTemplate));
        template.Items = items;
        return template;
    }

    private static LocationTable CreateLocationTable(Location bigmap, Location develop)
        => new()
        {
            Bigmap = bigmap,
            Develop = develop,
            Factory4Day = new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = new Location(),
            Lighthouse2 = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = new Location(),
            SandboxHigh = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            Base = new LocationsBase { Paths = [] }
        };

    private static SptLocaleCatalog CreateLocaleCatalog()
    {
        var logger = DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, NoopLoggerProxy>();
        var localeServiceLogger = DispatchProxy.Create<ISptLogger<LocaleService>, NoopLoggerProxy>();
        var localeTable = new LocaleTable
        {
            Global = [],
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" }
        };
        var localeService = new LocaleService(
            localeServiceLogger,
            localeTable,
            new LocaleConfig
            {
                GameLocale = "en",
                ServerLocale = "en",
                ServerSupportedLocales = ["en"],
                Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            });
        return new SptLocaleCatalog(logger, localeService);
    }

#pragma warning disable CA1852
    private class NoopLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }
#pragma warning restore CA1852
}
