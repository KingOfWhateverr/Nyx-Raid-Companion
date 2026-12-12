using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Tests.TestSupport;
using NyxsQuestTracker.Server.Util;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestKeyCatalogAndNotesTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string MachineryKeyTpl = "5937ee6486f77408994ba448";
    private const string Dorm206KeyTpl = "5938603e86f77435642354f4";
    private const string UnknownKeyTpl = "593962ca86f774068014d9af";

    [Fact]
    public void QuestKeyCatalogLoadsShippedCatalogAndNormalizesEntries()
    {
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        var catalog = new QuestKeyCatalog(logger);

        // Checking (Background Check) -> Machinery key on bigmap
        var backgroundCheck = catalog.GetRequirementsForQuest("5936da9e86f7742d65037edf");
        var key = Assert.Single(backgroundCheck);
        Assert.Equal(MachineryKeyTpl, key.TemplateId);
        Assert.Equal("bigmap", key.MapId);
        Assert.False(key.Optional);

        // Operation Aquarius - Part 1 -> Dorm 206 key
        var aquarius = catalog.GetRequirementsForQuest("59689fbd86f7740d137ebfc4");
        Assert.Single(aquarius, static k => k.TemplateId == Dorm206KeyTpl && k.MapId == "bigmap");

        Assert.Contains(MachineryKeyTpl, catalog.GetAllKeyTemplateIds());
        Assert.Contains(Dorm206KeyTpl, catalog.GetAllKeyTemplateIds());

        // Custom DTO normalization and deduplication
        var custom = QuestKeyCatalog.CreateForTests(new QuestKeyFileDto
        {
            Version = 999,
            Quests = new Dictionary<string, List<QuestKeyFileEntryDto>>
            {
                [" q-custom "] =
                [
                    new QuestKeyFileEntryDto { Tpl = $" {MachineryKeyTpl} ", MapId = "BIGMAP", Room = " Truck ", Optional = true },
                    new QuestKeyFileEntryDto { Tpl = MachineryKeyTpl, MapId = "bigmap", Room = "Duplicate", Optional = false },
                ],
            },
        });

        var normalized = custom.GetRequirementsForQuest("Q-CUSTOM");
        var only = Assert.Single(normalized);
        Assert.Equal(MachineryKeyTpl, only.TemplateId);
        Assert.Equal("bigmap", only.MapId);
        Assert.Equal("Truck", only.Room);
        Assert.True(only.Optional);
    }

    [Fact]
    public void OwnedKeyStatusExtractorClassifiesPouchCarriedStashUsesAndInvalidatesItemsVersion()
    {
        var templates = CreateTemplateTable();
        templates.Items[new MongoId(Dorm206KeyTpl)] = new TemplateItem
        {
            Id = new MongoId(Dorm206KeyTpl),
            Name = "dorm_206_key",
            Properties = new TemplateItemProperties
            {
                MaximumNumberOfUsage = 40,
            },
        };
        templates.Items[new MongoId(MachineryKeyTpl)] = new TemplateItem
        {
            Id = new MongoId(MachineryKeyTpl),
            Name = "machinery_key",
            Properties = new TemplateItemProperties
            {
                MaximumNumberOfUsage = 1,
            },
        };
        var itemCatalog = new SptItemTemplateCatalog(templates);

        var itemsStashAndPouch = new List<object?>
        {
            new TestItem { Id = "eq-root", Template = "eq", ParentId = null, SlotId = null },
            new TestItem { Id = "stash-root", Template = "st", ParentId = null, SlotId = null },
            new TestItem { Id = "pouch-id", Template = "sec", ParentId = "eq-root", SlotId = "SecuredContainer" },
            new TestItem { Id = "keytool-id", Template = "kt", ParentId = "pouch-id", SlotId = "main" },
            new TestItem { Id = "backpack-id", Template = "bp", ParentId = "eq-root", SlotId = "Backpack" },

            // 1 Dorm206 key inside keytool inside SecuredContainer with 5 uses spent -> 35 remaining
            new TestItem
            {
                Id = "k-pouch",
                Template = Dorm206KeyTpl,
                ParentId = "keytool-id",
                SlotId = "main",
                Upd = new TestUpd { Key = new TestKeyUpd { NumberOfUsages = 5 } },
            },
            // 1 Dorm206 key in Stash with 12 uses spent -> 28 remaining (best remaining across copies is 35)
            new TestItem
            {
                Id = "k-stash",
                Template = Dorm206KeyTpl,
                ParentId = "stash-root",
                SlotId = "hideout",
                Upd = new TestUpd { Key = new TestKeyUpd { NumberOfUsages = 12 } },
            },
            // 1 Machinery key carried in backpack (unused -> 1 remaining)
            new TestItem
            {
                Id = "k-carried",
                Template = MachineryKeyTpl,
                ParentId = "backpack-id",
                SlotId = "main",
                Upd = new TestUpd { Key = new TestKeyUpd { NumberOfUsages = 0 } },
            },
        };

        var pmc = new TestPmc
        {
            Inventory = new TestInventory
            {
                Equipment = "eq-root",
                Stash = "stash-root",
                Items = itemsStashAndPouch,
            },
        };

        var trackedKeys = new HashSet<string>(
            [Dorm206KeyTpl, MachineryKeyTpl, UnknownKeyTpl],
            StringComparer.OrdinalIgnoreCase);

        var extracted = OwnedKeyStatusExtractor.Extract(pmc, itemsStashAndPouch, trackedKeys, itemCatalog);
        Assert.Equal(2, extracted.Count);

        var dorm206 = Assert.Single(extracted, static k => k.TemplateId == Dorm206KeyTpl);
        Assert.Equal(1, dorm206.InPouchCount);
        Assert.Equal(1, dorm206.InStashCount);
        Assert.Equal(0, dorm206.CarriedCount);
        Assert.Equal(35, dorm206.RemainingUses);
        Assert.Equal(40, dorm206.MaxUses);

        var machinery = Assert.Single(extracted, static k => k.TemplateId == MachineryKeyTpl);
        Assert.Equal(0, machinery.InPouchCount);
        Assert.Equal(0, machinery.InStashCount);
        Assert.Equal(1, machinery.CarriedCount);
        Assert.Equal(1, machinery.RemainingUses);
        Assert.Equal(1, machinery.MaxUses);

        // Moving Dorm 206 pouch key into stash or changing remaining uses must alter itemsVersion
        var profile = new QuestStatusProfileDto(ProfileAId, "Alpha", "Usec", 10, 5000);
        var v1 = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-1",
            trackedKeys,
            [],
            ownedKeys: extracted);
        var movedOwned = extracted
            .Select(k => k.TemplateId == Dorm206KeyTpl
                ? k with { InPouchCount = 0, InStashCount = 2 }
                : k)
            .ToArray();
        var v2 = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-1",
            trackedKeys,
            [],
            ownedKeys: movedOwned);
        var usedOwned = extracted
            .Select(k => k.TemplateId == Dorm206KeyTpl
                ? k with { RemainingUses = 34 }
                : k)
            .ToArray();
        var v3 = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "idx-1",
            trackedKeys,
            [],
            ownedKeys: usedOwned);

        Assert.NotEqual(v1, v2);
        Assert.NotEqual(v1, v3);
    }

    [Fact]
    public void QuestNotesStoreNormalizesEnforcesCapsDeletesBlanksAndReloadsFromDisk()
    {
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-notes-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = IOPath.Combine(tempDir, "notes.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new QuestNotesStore(filePath, logger);

            var longText = new string('x', QuestNotesStore.MaxNoteLength + 50);
            var afterSet = store.SetNote("  profile-a ", " q-1 ", $"  {longText}  ");
            Assert.Single(afterSet);
            Assert.Equal(QuestNotesStore.MaxNoteLength, afterSet["q-1"].Length);

            store.SetNote("profile-b", "q-other", "Bring flare");
            Assert.Single(store.GetNotes("profile-b"));

            // Reload from disk verifies persistence & profile isolation
            var reloaded = new QuestNotesStore(filePath, logger);
            Assert.Equal(QuestNotesStore.MaxNoteLength, reloaded.GetNotes("profile-a")["q-1"].Length);
            Assert.Equal("Bring flare", reloaded.GetNotes("profile-b")["q-other"]);

            // Blank note removes the entry
            var afterDelete = reloaded.SetNote("profile-a", "q-1", "   ");
            Assert.Empty(afterDelete);
            Assert.Single(reloaded.GetNotes("profile-b"));

            // Cap at 500 notes per profile
            var bulk = Enumerable.Range(1, QuestNotesStore.MaxNotesPerProfile + 20)
                .ToDictionary(i => $"q-{i:D4}", i => $"Note {i}");
            var replaced = reloaded.ReplaceNotes("profile-a", bulk);
            Assert.Equal(QuestNotesStore.MaxNotesPerProfile, replaced.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task HandleNotesGetAndPostSupportSingleUpsertDeleteBulkReplaceAndValidation()
    {
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-notes-ep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = IOPath.Combine(tempDir, "notes.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new QuestNotesStore(filePath, logger);
            var (profileResolver, _) = CreateProfileResolver(
                logger,
                CreateProfile(ProfileAId, "Alpha", "Usec", 20),
                CreateProfile(ProfileBId, "Bravo", "Bear", 15));

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            using var provider = services.BuildServiceProvider();

            // 1. Single upsert
            var postSingle = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","questId":" q1 ","note":"  Check Dorm 205  "}""");
            await QuestBoardSettingsEndpoints.HandleNotesPostAsync(postSingle, logger);
            Assert.Equal(StatusCodes.Status200OK, postSingle.Response.StatusCode);
            using (var doc = ReadResponseJson(postSingle))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(
                    "Check Dorm 205",
                    doc.RootElement.GetProperty("notes").GetProperty("q1").GetString());
            }

            // 2. Delete via blank note
            var deleteSingle = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","questId":"q1","note":"   "}""");
            await QuestBoardSettingsEndpoints.HandleNotesPostAsync(deleteSingle, logger);
            Assert.Equal(StatusCodes.Status200OK, deleteSingle.Response.StatusCode);

            // 3. Bulk replace + GET isolation
            var bulkReplace = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","notes":{"q2":"Night raid","q3":""} }""");
            await QuestBoardSettingsEndpoints.HandleNotesPostAsync(bulkReplace, logger);
            Assert.Equal(StatusCodes.Status200OK, bulkReplace.Response.StatusCode);

            var getA = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await QuestBoardSettingsEndpoints.HandleNotesGetAsync(getA, logger);
            using (var getDoc = ReadResponseJson(getA))
            {
                var notesEl = getDoc.RootElement.GetProperty("notes");
                Assert.Equal("Night raid", notesEl.GetProperty("q2").GetString());
                Assert.False(notesEl.TryGetProperty("q3", out _));
            }

            var getB = CreateGetContext(provider, $"?profileId={ProfileBId}");
            await QuestBoardSettingsEndpoints.HandleNotesGetAsync(getB, logger);
            using (var getBDoc = ReadResponseJson(getB))
            {
                Assert.Empty(getBDoc.RootElement.GetProperty("notes").EnumerateObject());
            }

            // 4. Invalid payloads return 400
            foreach (var badJson in new[]
                     {
                         $$"""{"profileId":"{{ProfileAId}}"}""",
                         $$"""{"profileId":"{{ProfileAId}}","questId":"   ","note":"abc"}""",
                         $$"""{"profileId":"{{ProfileAId}}","questId":"q1","note":123}""",
                         $$"""{"profileId":"{{ProfileAId}}","notes":["a"]}""",
                         $$"""{"profileId":"{{ProfileAId}}","notes":{"q1":99} }""",
                     })
            {
                var badCtx = CreateJsonPostContext(provider, badJson);
                await QuestBoardSettingsEndpoints.HandleNotesPostAsync(badCtx, logger);
                Assert.Equal(StatusCodes.Status400BadRequest, badCtx.Response.StatusCode);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static (SelectedPmcProfileResolver Resolver, SaveServer SaveServer) CreateProfileResolver(
        ISptLogger<NyxsQuestTrackerMod> logger,
        params SptProfile[] profiles)
    {
        var saveServer = new SaveServer(
            fileUtil: null!,
            saveLoadRouters: [],
            jsonUtil: null!,
            hashUtil: null!,
            profileValidatorService: null!,
            backupService: null!,
            logger: TestLoggerFactory.Create<SaveServer>(),
            coreConfig: null!);

        foreach (var profile in profiles)
        {
            saveServer.AddProfile(profile);
        }

        var profileHelper = new ProfileHelper(
            logger: TestLoggerFactory.Create<ProfileHelper>(),
            templateTable: null!,
            globalTable: null!,
            cloner: null!,
            saveServer: saveServer,
            watermark: null!,
            timeUtil: new TimeUtil(),
            serverLocalisationService: null!,
            inventoryConfig: null!);

        var activityService = new ProfileActivityService(new TimeUtil(), saveServer);
        var activeTracker = new ActiveProfileTracker(activityService);
        var selectionService = new ProfileSelectionService(
            profileHelper,
            activeTracker,
            new SelectedProfileStore(logger));

        return (new SelectedPmcProfileResolver(selectionService), saveServer);
    }

    private static SptProfile CreateProfile(string profileId, string nickname, string side, int level)
        => new()
        {
            ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new SptInfo
                    {
                        Nickname = nickname,
                        Side = side,
                        Level = level,
                        Experience = 0,
                    },
                },
            },
        };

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
            LeagueRanks = [],
        };

    private static DefaultHttpContext CreateGetContext(IServiceProvider services, string? queryString = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    private sealed class TestPmc
    {
        public TestInventory? Inventory { get; init; }
    }

    private sealed class TestInventory
    {
        public string? Equipment { get; init; }
        public string? Stash { get; init; }
        public List<object?> Items { get; init; } = [];
    }

    private sealed class TestItem
    {
        public string Id { get; init; } = string.Empty;
        public string Template { get; init; } = string.Empty;
        public string? ParentId { get; init; }
        public string? SlotId { get; init; }
        public TestUpd? Upd { get; init; }
    }

    private sealed class TestUpd
    {
        public TestKeyUpd? Key { get; init; }
    }

    private sealed class TestKeyUpd
    {
        public int NumberOfUsages { get; init; }
    }
}
