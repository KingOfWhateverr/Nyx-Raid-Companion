using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardUiMetadataAndAvatarTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";

    [Fact]
    public void BuildMetaPayloadContainsBootstrapTradersMapsCollectorAndBuildInfo()
    {
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nqt-meta-avatar-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var avatarPath = IOPath.Combine(tempDirectory, "prapor.png");
            File.WriteAllBytes(avatarPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            var tradersTable = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Avatar = "/files/trader/prapor.png", Nickname = "Prapor" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
                [new MongoId(TherapistId)] = new Trader { Base = new TraderBase { Nickname = "Therapist" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] }
            };
            var imageRoutes = new ImageRouterService();
            var fileUtil = new FileUtil();
            imageRoutes.AddRoute("/files/trader/prapor", avatarPath);
            var traderAvatars = new TraderAvatarResolver(tradersTable, imageRoutes, fileUtil);

            var (localeCatalog, displayNameResolver) = CreateLocaleAndDisplayResolvers(tradersTable);
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);

            var tree = new QuestTreeIndexResponseDto(
                ApiVersion: "1.0.0",
                IndexVersion: "idx-123",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 5,
                Stats: new QuestTreeIndexStatsDto(2, 0, 0, 0),
                Traders:
                [
                    new QuestTreeTraderDto(TherapistId, "Therapist", []),
                    new QuestTreeTraderDto(PraporId, "Prapor", [])
                ]);

            var indexState = new QuestIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null);
            var payloadObj = RaidBoardUiMetadataHelper.BuildMetaPayload(
                global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.ModVersion,
                tree,
                indexState,
                mapLocale,
                traderLocale,
                traderAvatars,
                displayNameResolver);

            var json = JsonSerializer.Serialize(payloadObj, RaidBoardEndpointUtilities.JsonOptions);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            Assert.Equal("idx-123", root.GetProperty("indexVersion").GetString());
            Assert.Equal("5c51aac186f77432ea65c552", root.GetProperty("collectorQuestId").GetString());
            Assert.Equal("Ready", root.GetProperty("indexState").GetProperty("state").GetString());
            Assert.True(root.GetProperty("specialItemTpls").ValueKind == JsonValueKind.Array);

            var rebuilding = RaidBoardUiMetadataHelper.BuildMetaPayload(
                global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.ModVersion, tree,
                indexState with { State = "Building", CompletedUtc = null },
                mapLocale, traderLocale, traderAvatars, displayNameResolver);
            var mapsProperty = payloadObj.GetType().GetProperty("maps")!;
            Assert.Same(mapsProperty.GetValue(payloadObj), mapsProperty.GetValue(rebuilding));
            var liveState = JsonSerializer.SerializeToElement(rebuilding).GetProperty("indexState");
            Assert.Equal("Building", liveState.GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.Null, liveState.GetProperty("completedUtc").ValueKind);

            var traders = root.GetProperty("traders");
            Assert.Equal(2, traders.GetArrayLength());
            Assert.Equal(PraporId, traders[0].GetProperty("traderId").GetString());
            Assert.Equal("prapor", traders[0].GetProperty("slug").GetString());
            Assert.Equal($"/raidboard/assets/traders/{PraporId}", traders[0].GetProperty("avatarUrl").GetString());
            Assert.Equal(TherapistId, traders[1].GetProperty("traderId").GetString());
            Assert.Equal(JsonValueKind.Null, traders[1].GetProperty("avatarUrl").ValueKind);

            var maps = root.GetProperty("maps").EnumerateArray().ToList();
            Assert.Contains(maps, m =>
                m.GetProperty("mapId").GetString() == MapConstants.AnyLocationId &&
                m.GetProperty("isSynthetic").GetBoolean());
            Assert.Contains(maps, m =>
                m.GetProperty("mapId").GetString() == "bigmap" &&
                !m.GetProperty("isSynthetic").GetBoolean() &&
                m.GetProperty("bannerUrl").GetString() == "/raidboard/assets/maps/bigmap");
            Assert.DoesNotContain(maps, m => m.GetProperty("mapId").GetString() == "factory4_night");

            // Ensure maps appear sorted by UI order index.
            var orders = maps.Select(m => m.GetProperty("order").GetInt32()).ToList();
            Assert.Equal(orders.OrderBy(o => o).ToList(), orders);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task WriteTraderAvatarEndpointServesPngSupportsEtagAndReturns404ForMissingTrader()
    {
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nqt-avatar-ep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            var avatarPath = IOPath.Combine(tempDirectory, "prapor.png");
            File.WriteAllBytes(avatarPath, pngBytes);

            var tradersTable = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Avatar = "/files/trader/prapor.png" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] }
            };
            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/trader/prapor", avatarPath);
            var traderAvatars = new TraderAvatarResolver(tradersTable, imageRoutes, new FileUtil());

            var services = new ServiceCollection();
            services.AddSingleton(traderAvatars);
            using var provider = services.BuildServiceProvider();

            // Valid avatar request returns 200 + PNG bytes + ETag.
            var okContext = new DefaultHttpContext
            {
                RequestServices = provider
            };
            okContext.Request.RouteValues["traderId"] = PraporId;
            okContext.Response.Body = new MemoryStream();

            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(okContext);

            Assert.Equal(StatusCodes.Status200OK, okContext.Response.StatusCode);
            Assert.Equal("image/png", okContext.Response.ContentType);
            var etag = okContext.Response.Headers.ETag.ToString();
            Assert.False(string.IsNullOrWhiteSpace(etag));
            okContext.Response.Body.Position = 0;
            var actualBytes = ((MemoryStream)okContext.Response.Body).ToArray();
            Assert.Equal(pngBytes, actualBytes);

            // Revalidation with matching ETag returns 304 Not Modified.
            var notModifiedContext = new DefaultHttpContext
            {
                RequestServices = provider
            };
            notModifiedContext.Request.RouteValues["traderId"] = PraporId;
            notModifiedContext.Request.Headers.IfNoneMatch = etag;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(notModifiedContext);
            Assert.Equal(StatusCodes.Status304NotModified, notModifiedContext.Response.StatusCode);

            // Missing trader returns 404.
            var missingContext = new DefaultHttpContext
            {
                RequestServices = provider
            };
            missingContext.Request.RouteValues["traderId"] = TherapistId;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(missingContext);
            Assert.Equal(StatusCodes.Status404NotFound, missingContext.Response.StatusCode);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void MapUiOrderIndexClassifiesEverySyntheticBucket()
    {
        var shuffled = new[]
        {
            MapConstants.NoMapId,
            MapConstants.EquipmentId,
            MapConstants.HandInId,
            MapConstants.SellId,
            MapConstants.ArenaId,
            MapConstants.HideoutId,
            MapConstants.GunsmithId,
            MapConstants.LoyaltyId,
            MapConstants.QuestId,
            MapConstants.SkillId,
            MapConstants.AnyLocationId,
        };

        var ordered = shuffled.OrderBy(RaidBoardUiMetadataHelper.GetMapUiOrderIndex);

        Assert.Equal(
            [
                MapConstants.AnyLocationId,
                MapConstants.SkillId,
                MapConstants.QuestId,
                MapConstants.LoyaltyId,
                MapConstants.GunsmithId,
                MapConstants.SellId,
                MapConstants.EquipmentId,
                MapConstants.HideoutId,
                MapConstants.HandInId,
                MapConstants.ArenaId,
                MapConstants.NoMapId,
            ],
            ordered);
    }

    [Fact]
    public void MapUiOrderIndexPreservesRaidBoardLocationOrder()
    {
        var shuffled = new[]
        {
            "labyrinth",
            "interchange",
            "bigmap",
            "terminal",
            "sandbox",
            "factory4_night",
            "shoreline",
            "woods",
        };

        var ordered = shuffled.OrderBy(RaidBoardUiMetadataHelper.GetMapUiOrderIndex);

        Assert.Equal(
            ["sandbox", "bigmap", "factory4_night", "woods", "shoreline", "interchange", "terminal", "labyrinth"],
            ordered);
    }

    [Fact]
    public void MapUiOrderIndexHandlesAliasesAndUnknownValuesWithoutOverflow()
    {
        Assert.Equal(
            RaidBoardUiMetadataHelper.GetMapUiOrderIndex("bigmap"),
            RaidBoardUiMetadataHelper.GetMapUiOrderIndex("Customs"));
        Assert.Equal(
            RaidBoardUiMetadataHelper.GetMapUiOrderIndex("factory4_day"),
            RaidBoardUiMetadataHelper.GetMapUiOrderIndex("factory4_night"));

        var unknownOrder = RaidBoardUiMetadataHelper.GetMapUiOrderIndex("future_modded_location");
        Assert.True(unknownOrder >= 0);
        Assert.True(unknownOrder > RaidBoardUiMetadataHelper.GetMapUiOrderIndex(MapConstants.ArenaId));
        Assert.True(unknownOrder < RaidBoardUiMetadataHelper.GetMapUiOrderIndex(MapConstants.NoMapId));
    }

    private static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames) CreateLocaleAndDisplayResolvers(
        TradersTable tradersTable)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();
        var localeTable = new LocaleTable
        {
            Global = [],
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" }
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
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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
            LeagueRanks = []
        });
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var questLocale = new QuestLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            questLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(tradersTable)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNameResolver);
    }
}
