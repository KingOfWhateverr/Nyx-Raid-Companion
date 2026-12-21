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
    public async Task TaskImagesAndFactionCrestsUseContainedFilesAndSupportConditionalRequests()
    {
        const string taskId = "5936d90786f7742b1420ba5b";
        var id = new MongoId(taskId);
        var temp = Directory.CreateTempSubdirectory("nrc-task-image-");
        var images = IOPath.Combine(temp.FullName, "images");
        try
        {
            var routed = WriteImage(images, IOPath.Combine("quest", "icon"), "routed.jpg");
            var disk = WriteImage(images, IOPath.Combine("quest", "icon"), "image.jpg");
            var outside = WriteImage(temp.FullName, "images-other", "outside.jpg");
            var crest = WriteImage(images, "launcher", "side_usec.png");
            var template = Activator.CreateInstance<Quest>() with
            {
                Id = id,
                CanShowNotificationsInGame = false,
                Conditions = null!,
                Description = string.Empty,
                Name = string.Empty,
                TraderId = new MongoId(PraporId),
                Location = "any",
                Image = "/files/quest/icon/Image.jpg",
                Type = default,
                Restartable = false,
                Side = "Pmc",
            };
            var templates = CreateTemplateTable();
            templates.Quests[id] = template;
            var routes = new ImageRouterService();
            var resolver = new TaskImageResolver(templates, routes, new FileUtil(), images);

            routes.AddRoute("/files/quest/icon/image", routed);
            Assert.True(resolver.TryGetTaskImageFilePath(taskId, out var taskPath));
            Assert.Equal(routed, taskPath);
            Assert.Equal($"/raidboard/assets/tasks/{taskId}", resolver.GetTaskImageAssetUrl(taskId));
            Assert.True(resolver.TryGetFactionCrestFilePath(" USEC ", out var crestPath));
            Assert.Equal(crest, crestPath);
            Assert.False(resolver.TryGetFactionCrestFilePath("../side_bear.png", out _));
            Assert.False(resolver.TryGetFactionCrestFilePath("scav", out _));
            Assert.False(resolver.TryGetTaskImageFilePath($"%2e%2e/{taskId}", out _));

            templates.Quests[id] = template with { Image = "/files/quest/icon/image.jpg" };
            var outsideRoutes = new ImageRouterService();
            outsideRoutes.AddRoute("/files/quest/icon/image", outside);
            var fallback = new TaskImageResolver(templates, outsideRoutes, new FileUtil(), images);
            Assert.True(fallback.TryGetTaskImageFilePath(taskId, out var fallbackPath));
            Assert.Equal(disk, fallbackPath);
            File.Delete(disk);
            Assert.False(fallback.TryGetTaskImageFilePath(taskId, out _));
            var alternate = WriteImage(images, IOPath.Combine("quest", "icon"), "image.png");
            Assert.True(fallback.TryGetTaskImageFilePath(taskId, out var alternatePath));
            Assert.Equal(alternate, alternatePath);

            templates.Quests[id] = template with { Image = "/files/quest/icon/%2e%2e/routed.jpg" };
            Assert.False(resolver.TryGetTaskImageFilePath(taskId, out _));
            templates.Quests[id] = template with { Image = "/files/quest/icon/%252e%252e/routed.jpg" };
            Assert.Null(resolver.GetTaskImageAssetUrl(taskId));
            templates.Quests[id] = template;

            using var provider = new ServiceCollection().AddSingleton(resolver).BuildServiceProvider();
            var context = new DefaultHttpContext { RequestServices = provider };
            context.Request.RouteValues["taskId"] = taskId;
            using var body = new MemoryStream();
            context.Response.Body = body;
            await RaidBoardUiEndpoints.WriteTaskImageAsync(context);

            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            Assert.Equal("image/jpeg", context.Response.ContentType);
            Assert.Equal("public, max-age=300, must-revalidate", context.Response.Headers.CacheControl.ToString());
            Assert.NotEmpty(context.Response.Headers.ETag.ToString());
            Assert.NotEmpty(context.Response.Headers.LastModified.ToString());
            Assert.Equal(new byte[] { 1, 2, 3 }, body.ToArray());

            var revalidated = new DefaultHttpContext { RequestServices = provider };
            revalidated.Request.RouteValues["taskId"] = taskId;
            revalidated.Request.Headers.IfModifiedSince = context.Response.Headers.LastModified;
            await RaidBoardUiEndpoints.WriteTaskImageAsync(revalidated);
            Assert.Equal(StatusCodes.Status304NotModified, revalidated.Response.StatusCode);

            var tagged = new DefaultHttpContext { RequestServices = provider };
            tagged.Request.RouteValues["taskId"] = taskId;
            tagged.Request.Headers.IfNoneMatch = context.Response.Headers.ETag;
            await RaidBoardUiEndpoints.WriteTaskImageAsync(tagged);
            Assert.Equal(StatusCodes.Status304NotModified, tagged.Response.StatusCode);

            var invalid = new DefaultHttpContext { RequestServices = provider };
            invalid.Request.RouteValues["taskId"] = "../image.jpg";
            await RaidBoardUiEndpoints.WriteTaskImageAsync(invalid);
            Assert.Equal(StatusCodes.Status404NotFound, invalid.Response.StatusCode);
            Assert.Equal("no-store", invalid.Response.Headers.CacheControl.ToString());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void HandbookCatalogInheritsCategoryIconsAndRejectsUnsafeAssetNames()
    {
        var parent = new MongoId("5b47574386f77428ca22b33f");
        var child = new MongoId("5b47574386f77428ca22b33e");
        var cycle = new MongoId("5b47574386f77428ca22b33d");
        var keyTpl = new MongoId("5937ee6486f77408994ba448");
        var otherTpl = new MongoId("5449016a4bdc2d6f028b456f");
        var handbook = new HandbookBase
        {
            Categories =
            [
                new HandbookCategory { Id = parent, Icon = "/files/handbook/icon_keys.png" },
                new HandbookCategory { Id = child, ParentId = parent, Icon = "/files/handbook/" },
                new HandbookCategory { Id = cycle, ParentId = cycle, Icon = "/files/handbook/../icon_keys.png" },
            ],
            Items =
            [
                new HandbookItem { Id = keyTpl, ParentId = child, Price = 15300 },
                new HandbookItem { Id = otherTpl, ParentId = cycle, Price = 1 },
            ],
        };
        var temp = Directory.CreateTempSubdirectory("nrc-handbook-");
        try
        {
            var handbookPath = WriteImage(temp.FullName, "handbook", "icon_keys.png");
            var hideoutPath = WriteImage(temp.FullName, "hideout", "icon_hideout_unlocked.png");
            var catalog = new HandbookAssetAndPriceCatalog(
                CreateTemplateTable() with { Handbook = handbook }, new ImageRouterService(), new FileUtil(), temp.FullName);

            Assert.True(catalog.TryGetItemMetadata(keyTpl.ToString().ToUpperInvariant(), out var key));
            Assert.Equal(new HandbookItemMetadata("icon_keys.png", 15300), key);
            Assert.True(catalog.TryGetItemMetadata(otherTpl.ToString(), out var other));
            Assert.Equal(new HandbookItemMetadata(null, 1), other);
            Assert.False(catalog.TryGetItemMetadata("unknown", out _));
            Assert.True(catalog.TryGetHandbookIconFilePath("icon_keys.png", out var handbookIcon));
            Assert.Equal(handbookPath, handbookIcon);
            Assert.True(catalog.TryGetHideoutIconFilePath("icon_hideout_unlocked.png", out var hideoutIcon));
            Assert.Equal(hideoutPath, hideoutIcon);

            Assert.False(catalog.TryGetHandbookIconFilePath("../handbook/icon_keys.png", out _));
            Assert.False(catalog.TryGetHandbookIconFilePath("%2e%2e%2ficon_keys.png", out _));
            Assert.False(catalog.TryGetHandbookIconFilePath("ICON_KEYS.png", out _));
            Assert.False(catalog.TryGetHideoutIconFilePath("..\\hideout\\icon_hideout_unlocked.png", out _));
            Assert.False(catalog.TryGetHideoutIconFilePath("icon_hideout_unlocked.png:stream", out _));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void BuildMetaPayloadContainsBootstrapTradersMapsCollectorAndBuildInfo()
    {
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nrc-meta-avatar-{Guid.NewGuid():N}");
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

            var tree = new TaskTreeIndexResponseDto(
                ApiVersion: "1.1.0",
                IndexVersion: "idx-123",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 5,
                Stats: new TaskTreeIndexStatsDto(2, 0, 0, 0),
                Traders:
                [
                    new TaskTreeTraderDto(TherapistId, "Therapist", []),
                    new TaskTreeTraderDto(PraporId, "Prapor", [])
                ]);

            var indexState = new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null);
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
            Assert.Equal("5c51aac186f77432ea65c552", root.GetProperty("collectorTaskId").GetString());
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
    public void MissingAvatarRouteFallsBackOnlyToSafeTraderFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = IOPath.Combine(root.CreateSubdirectory("trader/avatar").FullName, "portrait.png");
            File.WriteAllBytes(file, [1]);
            var trader = new TraderBase { Avatar = "/files/trader/avatar/portrait.png" };
            var traders = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader { Base = trader, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] }
            };
            var resolver = new TraderAvatarResolver(traders, new ImageRouterService(), new FileUtil(), root.FullName);
            Assert.True(resolver.TryGetAvatarFilePath(PraporId, out var path));
            Assert.Equal(file, path);
            trader.Avatar = "/files/trader/%2e%2e/portrait.png";
            Assert.False(resolver.TryGetAvatarFilePath(PraporId, out _));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task WriteTraderAvatarEndpointServesPngSupportsEtagAndReturns404ForMissingTrader()
    {
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nrc-avatar-ep-{Guid.NewGuid():N}");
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
            MapConstants.TaskId,
            MapConstants.SkillId,
            MapConstants.AnyLocationId,
        };

        var ordered = shuffled.OrderBy(RaidBoardUiMetadataHelper.GetMapUiOrderIndex);

        Assert.Equal(
            [
                MapConstants.AnyLocationId,
                MapConstants.SkillId,
                MapConstants.TaskId,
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
        var templates = new SptItemTemplateCatalog(CreateTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(tradersTable)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));

        return (localeCatalog, displayNameResolver);
    }

    private static TemplateTable CreateTemplateTable()
        => new()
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
        };

    private static string WriteImage(string root, string directory, string fileName)
    {
        var folder = IOPath.Combine(root, directory);
        Directory.CreateDirectory(folder);
        var filePath = IOPath.Combine(folder, fileName);
        File.WriteAllBytes(filePath, [1, 2, 3]);
        return filePath;
    }
}
