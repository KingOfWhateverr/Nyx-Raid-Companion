using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Indexing.Rewards;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Tests.TestSupport;
using NyxsQuestTracker.Server.Util;
using NyxsQuestTracker.Server.Web.Endpoints;
using NyxsQuestTracker.Server.Web.Ui;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables.Globals;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;
using SptQuestStatus = SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus;

namespace NyxsQuestTracker.Server.Tests;

public sealed class ProgressionIntelAndPinsTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string ItemTplA = "333333333333333333333333";
    private const string ItemTplB = "444444444444444444444444";

    [Fact]
    public void PinnedQuestsStoreIsolatesProfilesNormalizesAndReloadsFromDisk()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-store");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, filePath);

            var savedA = store.SetPinnedQuestIds(
                "  profile-a  ",
                ["  q1  ", "Q1", "", "   ", "q2"]);
            var savedB = store.SetPinnedQuestIds(
                "profile-b",
                ["q3", "q4", "Q3"]);

            Assert.Equal(["q1", "q2"], savedA);
            Assert.Equal(["q3", "q4"], savedB);
            Assert.Equal(["q1", "q2"], store.GetPinnedQuestIds("PROFILE-A"));
            Assert.Equal(["q3", "q4"], store.GetPinnedQuestIds("profile-b"));
            Assert.Empty(store.GetPinnedQuestIds("unknown-profile"));
            Assert.Empty(store.GetPinnedQuestIds("   "));

            var reloaded = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(["q1", "q2"], reloaded.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["q3", "q4"], reloaded.GetPinnedQuestIds("profile-b"));

            var clearedA = reloaded.SetPinnedQuestIds("profile-a", []);
            Assert.Empty(clearedA);

            var reloadedAfterClear = new PinnedQuestsStore(logger, filePath);
            Assert.Empty(reloadedAfterClear.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["q3", "q4"], reloadedAfterClear.GetPinnedQuestIds("profile-b"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public async Task HandlePinsGetAndPostSupportPerProfileStorageFallbackAndRejectInvalidBodies()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-ep");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, filePath);
            var (profileResolver, _) = CreateProfileResolver(
                logger,
                CreateProfile(ProfileAId, "Alpha", "Usec", 20),
                CreateProfile(ProfileBId, "Bravo", "Bear", 15));

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            using var provider = services.BuildServiceProvider();

            var postAContext = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["  q-alpha  ","Q-ALPHA","","q-beta"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postAContext, logger);

            Assert.Equal(StatusCodes.Status200OK, postAContext.Response.StatusCode);
            Assert.Equal("no-store", postAContext.Response.Headers.CacheControl.ToString());
            using (var postADoc = ReadResponseJson(postAContext))
            {
                var root = postADoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(ProfileAId, root.GetProperty("profileId").GetString());
                Assert.Equal(
                    ["q-alpha", "q-beta"],
                    root.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            var postBContext = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileBId}}","pinnedQuestIds":["q-gamma"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postBContext, logger);
            Assert.Equal(StatusCodes.Status200OK, postBContext.Response.StatusCode);

            var getAContext = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await QuestBoardSettingsEndpoints.HandlePinsGetAsync(getAContext, logger);
            Assert.Equal(StatusCodes.Status200OK, getAContext.Response.StatusCode);
            Assert.Equal("no-store", getAContext.Response.Headers.CacheControl.ToString());
            using (var getADoc = ReadResponseJson(getAContext))
            {
                Assert.Equal(ProfileAId, getADoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(
                    ["q-alpha", "q-beta"],
                    getADoc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            var getBContext = CreateGetContext(provider, $"?profileId={ProfileBId}");
            await QuestBoardSettingsEndpoints.HandlePinsGetAsync(getBContext, logger);
            using (var getBDoc = ReadResponseJson(getBContext))
            {
                Assert.Equal(ProfileBId, getBDoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(
                    ["q-gamma"],
                    getBDoc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // Missing / non-array / non-string pinnedQuestIds payloads must return 400 Bad Request.
            foreach (var invalidPayload in new[]
                     {
                         $$"""{"profileId":"{{ProfileAId}}"}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":"q-alpha"}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":123}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q-alpha",42]}""",
                         """["q-alpha"]""",
                     })
            {
                var badContext = CreateJsonPostContext(provider, invalidPayload);
                await QuestBoardSettingsEndpoints.HandlePinsPostAsync(badContext, logger);
                Assert.Equal(StatusCodes.Status400BadRequest, badContext.Response.StatusCode);
                using var badDoc = ReadResponseJson(badContext);
                Assert.False(badDoc.RootElement.GetProperty("ok").GetBoolean());
            }

            // Omitted profileId falls back to SelectedPmcProfileResolver when profiles exist.
            var assemblyDir = IOPath.GetDirectoryName(typeof(NyxsQuestTrackerMod).Assembly.Location) ?? AppContext.BaseDirectory;
            var selectionFilePath = IOPath.Combine(assemblyDir, "data", "profile-selection.json");
            var selectionExistedBefore = File.Exists(selectionFilePath);
            var previousSelectionBytes = selectionExistedBefore ? File.ReadAllBytes(selectionFilePath) : null;
            try
            {
                var (fallbackResolver, _) = CreateProfileResolver(
                    logger,
                    CreateProfile(ProfileAId, "Alpha", "Usec", 20));
                var fallbackServices = new ServiceCollection();
                fallbackServices.AddSingleton(store);
                fallbackServices.AddSingleton(fallbackResolver);
                using var fallbackProvider = fallbackServices.BuildServiceProvider();

                var fallbackPostContext = CreateJsonPostContext(
                    fallbackProvider,
                    """{"pinnedQuestIds":["q-fallback"]}""");
                await QuestBoardSettingsEndpoints.HandlePinsPostAsync(fallbackPostContext, logger);
                Assert.Equal(StatusCodes.Status200OK, fallbackPostContext.Response.StatusCode);
                using (var fallbackPostDoc = ReadResponseJson(fallbackPostContext))
                {
                    Assert.Equal(ProfileAId, fallbackPostDoc.RootElement.GetProperty("profileId").GetString());
                    Assert.Equal(
                        ["q-fallback"],
                        fallbackPostDoc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                }

                var fallbackGetContext = CreateGetContext(fallbackProvider);
                await QuestBoardSettingsEndpoints.HandlePinsGetAsync(fallbackGetContext, logger);
                Assert.Equal(StatusCodes.Status200OK, fallbackGetContext.Response.StatusCode);
                using (var fallbackGetDoc = ReadResponseJson(fallbackGetContext))
                {
                    Assert.Equal(ProfileAId, fallbackGetDoc.RootElement.GetProperty("profileId").GetString());
                    Assert.Equal(
                        ["q-fallback"],
                        fallbackGetDoc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                }
            }
            finally
            {
                if (selectionExistedBefore && previousSelectionBytes is not null)
                {
                    File.WriteAllBytes(selectionFilePath, previousSelectionBytes);
                }
                else if (!selectionExistedBefore && File.Exists(selectionFilePath))
                {
                    File.Delete(selectionFilePath);
                }
            }

            // Omitted profileId with no profiles available returns 400 no_profile_selected.
            var (emptyResolver, _) = CreateProfileResolver(logger);
            var emptyServices = new ServiceCollection();
            emptyServices.AddSingleton(store);
            emptyServices.AddSingleton(emptyResolver);
            using var emptyProvider = emptyServices.BuildServiceProvider();

            var noProfileContext = CreateJsonPostContext(emptyProvider, """{"pinnedQuestIds":["q1"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(noProfileContext, logger);
            Assert.Equal(StatusCodes.Status400BadRequest, noProfileContext.Response.StatusCode);
            using var noProfileDoc = ReadResponseJson(noProfileContext);
            Assert.Equal("no_profile_selected", noProfileDoc.RootElement.GetProperty("error").GetString());
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void PinnedQuestsStoreNormalizesHideoutTargetsAndPreservesBothPinTypes()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-hideout-store");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            // Legacy pins.json without hideoutByProfileId must load cleanly.
            File.WriteAllText(
                filePath,
                """{"schemaVersion":1,"byProfileId":{"profile-a":["q1","q2"]}}""");

            var store = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(["q1", "q2"], store.GetPinnedQuestIds("profile-a"));
            Assert.Empty(store.GetPinnedHideoutTargets("profile-a"));

            var savedHideout = store.SetPinnedHideoutTargets(
                "  profile-a  ",
                ["  10 : 2 ", "00:01", "10:2", "-1:1", "10:0", "10:-1", "10", ":2", "10:", "abc:2", "10:2:3", "", "   ", " 3 : 4 "]);
            Assert.Equal(["10:2", "0:1", "3:4"], savedHideout);
            Assert.Equal(["q1", "q2"], store.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["10:2", "0:1", "3:4"], store.GetPinnedHideoutTargets("PROFILE-A"));
            Assert.Empty(store.GetPinnedHideoutTargets("unknown-profile"));
            Assert.Empty(store.GetPinnedHideoutTargets("   "));

            // Updating only quest pins must preserve hideout pins.
            var savedQuests = store.SetPinnedQuestIds("profile-a", ["q9"]);
            Assert.Equal(["q9"], savedQuests);
            Assert.Equal(["10:2", "0:1", "3:4"], store.GetPinnedHideoutTargets("profile-a"));

            // SetAllPins updates both atomically and reloads cleanly from disk.
            var (allQuests, allHideout) = store.SetAllPins("profile-b", ["q10"], ["5:1", "5:1"]);
            Assert.Equal(["q10"], allQuests);
            Assert.Equal(["5:1"], allHideout);

            // Clearing hideout pins on profile-a must preserve profile-a quest pins and profile-b hideout pins.
            Assert.Empty(store.SetPinnedHideoutTargets("profile-a", []));

            var reloaded = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(["q9"], reloaded.GetPinnedQuestIds("profile-a"));
            Assert.Empty(reloaded.GetPinnedHideoutTargets("profile-a"));
            Assert.Equal(["q10"], reloaded.GetPinnedQuestIds("profile-b"));
            Assert.Equal(["5:1"], reloaded.GetPinnedHideoutTargets("profile-b"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void PinnedQuestsStoreEnforcesMax500CapPerPinTypeAfterNormalizationAndDedup()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-cap");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, filePath);

            var questInputs = new List<string> { "  ", "quest-0", "QUEST-0" };
            questInputs.AddRange(Enumerable.Range(1, 504).Select(static i => $"  quest-{i}  "));
            var savedQuests = store.SetPinnedQuestIds(ProfileAId, questInputs);

            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, savedQuests.Count);
            Assert.Equal("quest-0", savedQuests[0]);
            Assert.Equal("quest-499", savedQuests[^1]);
            Assert.DoesNotContain("quest-500", savedQuests);

            var hideoutInputs = new List<string> { "bad", "-1:1", "0:1", "00:01" };
            hideoutInputs.AddRange(Enumerable.Range(1, 504).Select(static i => $" {i} : 1 "));
            var savedHideout = store.SetPinnedHideoutTargets(ProfileAId, hideoutInputs);

            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, savedHideout.Count);
            Assert.Equal("0:1", savedHideout[0]);
            Assert.Equal("499:1", savedHideout[^1]);
            Assert.DoesNotContain("500:1", savedHideout);

            var reloaded = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, reloaded.GetPinnedQuestIds(ProfileAId).Count);
            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, reloaded.GetPinnedHideoutTargets(ProfileAId).Count);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public async Task HandlePinsEndpointsSupportPartialHideoutUpdatesAndValidation()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-hideout-ep");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, filePath);
            var (profileResolver, _) = CreateProfileResolver(
                logger,
                CreateProfile(ProfileAId, "Alpha", "Usec", 20));

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            using var provider = services.BuildServiceProvider();

            // 1) POST only pinnedQuestIds
            var postQuests = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q1"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postQuests, logger);
            Assert.Equal(StatusCodes.Status200OK, postQuests.Response.StatusCode);
            using (var doc = ReadResponseJson(postQuests))
            {
                Assert.Equal(["q1"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Empty(doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().ToArray());
            }

            // 2) POST only pinnedHideoutTargets preserves pinnedQuestIds
            var postHideout = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedHideoutTargets":[" 10:2 ","0:1","10:2","invalid","4:0"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postHideout, logger);
            Assert.Equal(StatusCodes.Status200OK, postHideout.Response.StatusCode);
            using (var doc = ReadResponseJson(postHideout))
            {
                Assert.Equal(["q1"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2", "0:1"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // 3) GET returns both
            var getContext = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await QuestBoardSettingsEndpoints.HandlePinsGetAsync(getContext, logger);
            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            using (var doc = ReadResponseJson(getContext))
            {
                Assert.Equal(["q1"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2", "0:1"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // 4) POST both updates both
            var postBoth = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q2"],"pinnedHideoutTargets":["6:3"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postBoth, logger);
            Assert.Equal(StatusCodes.Status200OK, postBoth.Response.StatusCode);
            using (var doc = ReadResponseJson(postBoth))
            {
                Assert.Equal(["q2"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["6:3"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // 5) POST only pinnedQuestIds preserves non-empty pinnedHideoutTargets
            var postQuestsOnlyAfterHideout = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q3"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postQuestsOnlyAfterHideout, logger);
            Assert.Equal(StatusCodes.Status200OK, postQuestsOnlyAfterHideout.Response.StatusCode);
            using (var doc = ReadResponseJson(postQuestsOnlyAfterHideout))
            {
                Assert.Equal(["q3"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["6:3"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            var getAfterPartialQuests = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await QuestBoardSettingsEndpoints.HandlePinsGetAsync(getAfterPartialQuests, logger);
            Assert.Equal(StatusCodes.Status200OK, getAfterPartialQuests.Response.StatusCode);
            using (var doc = ReadResponseJson(getAfterPartialQuests))
            {
                Assert.Equal(["q3"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["6:3"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // 6) Invalid pinnedHideoutTargets payloads return 400 invalid_pinned_hideout_targets
            foreach (var invalidPayload in new[]
                     {
                         $$"""{"profileId":"{{ProfileAId}}","pinnedHideoutTargets":"10:2"}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedHideoutTargets":123}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedHideoutTargets":["10:2",42]}""",
                     })
            {
                var badContext = CreateJsonPostContext(provider, invalidPayload);
                await QuestBoardSettingsEndpoints.HandlePinsPostAsync(badContext, logger);
                Assert.Equal(StatusCodes.Status400BadRequest, badContext.Response.StatusCode);
                using var badDoc = ReadResponseJson(badContext);
                Assert.False(badDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_pinned_hideout_targets", badDoc.RootElement.GetProperty("error").GetString());
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void PinnedQuestsStoreSupportsCraftPinsPartialUpdatesAndLegacyJsonWithoutCraftsByProfileId()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-crafts-store");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            // Legacy pins.json without craftsByProfileId must load cleanly.
            File.WriteAllText(
                filePath,
                """{"schemaVersion":1,"byProfileId":{"profile-a":["q1"]},"hideoutByProfileId":{"profile-a":["10:2"]}}""");

            var store = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(["q1"], store.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["10:2"], store.GetPinnedHideoutTargets("profile-a"));
            Assert.Empty(store.GetPinnedCraftIds("profile-a"));

            var savedCrafts = store.SetPinnedCraftIds(
                "  profile-a  ",
                ["  craft-1  ", "CRAFT-1", "", "   ", "craft-2"]);
            Assert.Equal(["craft-1", "craft-2"], savedCrafts);
            Assert.Equal(["craft-1", "craft-2"], store.GetPinnedCraftIds("PROFILE-A"));
            Assert.Equal(["q1"], store.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["10:2"], store.GetPinnedHideoutTargets("profile-a"));
            Assert.Empty(store.GetPinnedCraftIds("unknown-profile"));
            Assert.Empty(store.GetPinnedCraftIds("   "));

            // Partial SetPins update for quests + hideout preserves craft pins.
            var partial = store.SetPins(
                "profile-a",
                updateQuests: true,
                questIds: ["q2"],
                updateHideout: true,
                hideoutTargets: ["11:1"]);
            Assert.Equal(["q2"], partial.PinnedQuestIds);
            Assert.Equal(["11:1"], partial.PinnedHideoutTargets);
            Assert.Equal(["craft-1", "craft-2"], partial.PinnedCraftIds);

            // Legacy 3-argument SetAllPins preserves craft pins.
            var legacyAll = store.SetAllPins("profile-a", ["q3"], ["12:1"]);
            Assert.Equal(["q3"], legacyAll.PinnedQuestIds);
            Assert.Equal(["12:1"], legacyAll.PinnedHideoutTargets);
            Assert.Equal(["craft-1", "craft-2"], store.GetPinnedCraftIds("profile-a"));

            // 4-argument SetAllPins updates all three on profile-b, and MaxPinsPerProfile cap applies.
            var craftInputs = Enumerable.Range(0, 505).Select(static i => $"  craft-{i}  ").ToList();
            var allB = store.SetAllPins("profile-b", ["q-b"], ["5:1"], craftInputs);
            Assert.Equal(["q-b"], allB.PinnedQuestIds);
            Assert.Equal(["5:1"], allB.PinnedHideoutTargets);
            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, allB.PinnedCraftIds.Count);
            Assert.Equal("craft-0", allB.PinnedCraftIds[0]);
            Assert.Equal("craft-499", allB.PinnedCraftIds[^1]);

            var reloaded = new PinnedQuestsStore(logger, filePath);
            Assert.Equal(["q3"], reloaded.GetPinnedQuestIds("profile-a"));
            Assert.Equal(["12:1"], reloaded.GetPinnedHideoutTargets("profile-a"));
            Assert.Equal(["craft-1", "craft-2"], reloaded.GetPinnedCraftIds("profile-a"));
            Assert.Equal(PinnedQuestsStore.MaxPinsPerProfile, reloaded.GetPinnedCraftIds("profile-b").Count);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public async Task HandlePinsEndpointsSupportCraftPinsPartialUpdatesAndValidation()
    {
        var tempDirectory = CreateTempDirectory("nqt-pins-crafts-ep");
        var filePath = IOPath.Combine(tempDirectory, "pins.json");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, filePath);
            var (profileResolver, _) = CreateProfileResolver(
                logger,
                CreateProfile(ProfileAId, "Alpha", "Usec", 20));

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            using var provider = services.BuildServiceProvider();

            var postAll = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q1"],"pinnedHideoutTargets":["10:2"],"pinnedCraftIds":[" craft-a ","CRAFT-A","craft-b"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postAll, logger);
            Assert.Equal(StatusCodes.Status200OK, postAll.Response.StatusCode);
            using (var doc = ReadResponseJson(postAll))
            {
                Assert.Equal(["q1"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["craft-a", "craft-b"], doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // Partial POST with only pinnedQuestIds preserves pinnedCraftIds and pinnedHideoutTargets.
            var postQuestsOnly = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedQuestIds":["q2"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postQuestsOnly, logger);
            Assert.Equal(StatusCodes.Status200OK, postQuestsOnly.Response.StatusCode);
            using (var doc = ReadResponseJson(postQuestsOnly))
            {
                Assert.Equal(["q2"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["craft-a", "craft-b"], doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // Partial POST with only pinnedCraftIds preserves quest and hideout pins.
            var postCraftsOnly = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedCraftIds":["craft-c"]}""");
            await QuestBoardSettingsEndpoints.HandlePinsPostAsync(postCraftsOnly, logger);
            Assert.Equal(StatusCodes.Status200OK, postCraftsOnly.Response.StatusCode);
            using (var doc = ReadResponseJson(postCraftsOnly))
            {
                Assert.Equal(["q2"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["craft-c"], doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // GET returns all three.
            var getContext = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await QuestBoardSettingsEndpoints.HandlePinsGetAsync(getContext, logger);
            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            using (var doc = ReadResponseJson(getContext))
            {
                Assert.Equal(["q2"], doc.RootElement.GetProperty("pinnedQuestIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["10:2"], doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray().Select(x => x.GetString()!).ToArray());
                Assert.Equal(["craft-c"], doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray().Select(x => x.GetString()!).ToArray());
            }

            // Invalid pinnedCraftIds payloads return 400 invalid_pinned_craft_ids.
            foreach (var invalidPayload in new[]
                     {
                         $$"""{"profileId":"{{ProfileAId}}","pinnedCraftIds":"craft-c"}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedCraftIds":123}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedCraftIds":null}""",
                         $$"""{"profileId":"{{ProfileAId}}","pinnedCraftIds":["craft-c",42]}""",
                     })
            {
                var badContext = CreateJsonPostContext(provider, invalidPayload);
                await QuestBoardSettingsEndpoints.HandlePinsPostAsync(badContext, logger);
                Assert.Equal(StatusCodes.Status400BadRequest, badContext.Response.StatusCode);
                using var badDoc = ReadResponseJson(badContext);
                Assert.False(badDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_pinned_craft_ids", badDoc.RootElement.GetProperty("error").GetString());
            }
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void ProgressionMetadataComputesCumulativeXpTraderLoyaltyAndMetaPayload()
    {
        var globals = CreateGlobalTable([0, 1000, 3017, 4415]);
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(PraporId),
                    Nickname = "Prapor",
                    LoyaltyLevels =
                    [
                        CreateLoyaltyLevel(1, 0, 0.0),
                        CreateLoyaltyLevel(15, 750_000, 0.2),
                        CreateLoyaltyLevel(26, 1_500_000, 0.35),
                        CreateLoyaltyLevel(36, 2_300_000, 0.5),
                    ]
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = []
            },
            [new MongoId(TherapistId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(TherapistId),
                    Nickname = "Therapist",
                    LoyaltyLevels =
                    [
                        CreateLoyaltyLevel(1, 0, 0.0),
                        CreateLoyaltyLevel(13, 400_000, 0.15),
                    ]
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = []
            }
        };

        var progressionMetadata = new SptProgressionMetadataProvider(globals, traders);

        Assert.Equal([0L, 1000L, 4017L, 8432L], progressionMetadata.GetPmcLevelCumulativeXp());
        var praporThresholds = progressionMetadata.GetTraderLoyaltyThresholds(PraporId.ToUpperInvariant());
        Assert.Equal(4, praporThresholds.Count);
        Assert.Equal(new TraderLoyaltyThresholdDto(1, 1, 0d, 0d), praporThresholds[0]);
        Assert.Equal(new TraderLoyaltyThresholdDto(2, 15, 750_000d, 0.2d), praporThresholds[1]);
        Assert.Equal(new TraderLoyaltyThresholdDto(3, 26, 1_500_000d, 0.35d), praporThresholds[2]);
        Assert.Equal(new TraderLoyaltyThresholdDto(4, 36, 2_300_000d, 0.5d), praporThresholds[3]);
        Assert.Empty(progressionMetadata.GetTraderLoyaltyThresholds("not-a-mongo-id"));
        Assert.Empty(progressionMetadata.GetTraderLoyaltyThresholds("999999999999999999999999"));

        var (localeCatalog, displayNameResolver, _) = CreateLocalizationStack(traders);
        var traderAvatars = new TraderAvatarResolver(traders, new ImageRouterService(), new FileUtil());
        var tree = new QuestTreeIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: "idx-meta",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new QuestTreeIndexStatsDto(2, 0, 0, 0),
            Traders:
            [
                new QuestTreeTraderDto(TherapistId, "Therapist", []),
                new QuestTreeTraderDto(PraporId, "Prapor", []),
            ]);
        var indexState = new QuestIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null);

        var payloadObj = QuestBoardUiMetadataHelper.BuildMetaPayload(
            global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.ModVersion,
            tree,
            indexState,
            new MapLocaleResolver(localeCatalog),
            new TraderLocaleResolver(localeCatalog),
            traderAvatars,
            displayNameResolver,
            progressionMetadata);

        var json = JsonSerializer.Serialize(payloadObj, QuestBoardEndpointUtilities.DumpJsonOptions);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(
            [0L, 1000L, 4017L, 8432L],
            root.GetProperty("pmcLevelCumulativeXp").EnumerateArray().Select(x => x.GetInt64()).ToArray());

        var metaTraders = root.GetProperty("traders").EnumerateArray().ToArray();
        Assert.Equal(2, metaTraders.Length);
        Assert.Equal(PraporId, metaTraders[0].GetProperty("traderId").GetString());
        var metaPraporThresholds = metaTraders[0].GetProperty("loyaltyThresholds").EnumerateArray().ToArray();
        Assert.Equal(4, metaPraporThresholds.Length);
        Assert.Equal(2, metaPraporThresholds[1].GetProperty("loyaltyLevel").GetInt32());
        Assert.Equal(15, metaPraporThresholds[1].GetProperty("minLevel").GetInt32());
        Assert.Equal(750_000d, metaPraporThresholds[1].GetProperty("minSalesSum").GetDouble());
        Assert.Equal(0.2d, metaPraporThresholds[1].GetProperty("minStanding").GetDouble());

        Assert.Equal(TherapistId, metaTraders[1].GetProperty("traderId").GetString());
        Assert.Equal(2, metaTraders[1].GetProperty("loyaltyThresholds").GetArrayLength());
    }

    [Fact]
    public void TraderStandingRewardHandlerPopulatesPositiveNegativeAndFallbackStandingDelta()
    {
        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            [new MongoId(TherapistId)] = new Trader { Base = new TraderBase { Id = new MongoId(TherapistId), Nickname = "Therapist" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
        };
        var (localeCatalog, displayNameResolver, _) = CreateLocalizationStack(traders);
        var traderLocale = new TraderLocaleResolver(localeCatalog);
        var rewardExtractor = new QuestIndexRewardExtractor(
            displayNameResolver,
            traderLocale,
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNameResolver));

        using var doc = JsonDocument.Parse($$"""
            {
              "rewards": {
                "Success": [
                  { "type": "TraderStanding", "target": "{{TherapistId}}", "value": 0.03 },
                  { "type": "TraderStanding", "target": "{{PraporId}}", "value": -0.05 },
                  { "type": "TraderStanding", "value": 0.02 }
                ]
              }
            }
            """);

        var rewards = rewardExtractor.ExtractQuestSuccessRewards(doc.RootElement, PraporId);

        Assert.Equal(3, rewards.Count);
        Assert.Equal("TraderStanding", rewards[0].Type);
        Assert.Equal(TherapistId, rewards[0].TargetTraderId);
        Assert.Equal(0.03d, rewards[0].StandingDelta);
        Assert.Contains("Therapist", rewards[0].Label, StringComparison.Ordinal);
        Assert.Contains("+0.03", rewards[0].Label, StringComparison.Ordinal);

        Assert.Equal("TraderStanding", rewards[1].Type);
        Assert.Equal(PraporId, rewards[1].TargetTraderId);
        Assert.Equal(-0.05d, rewards[1].StandingDelta);
        Assert.Contains("Prapor", rewards[1].Label, StringComparison.Ordinal);
        Assert.Contains("-0.05", rewards[1].Label, StringComparison.Ordinal);

        Assert.Equal("TraderStanding", rewards[2].Type);
        Assert.Equal(PraporId, rewards[2].TargetTraderId);
        Assert.Equal(0.02d, rewards[2].StandingDelta);

        var handler = new TraderStandingRewardHandler();
        Assert.True(handler.CanHandle("TraderStanding"));
        Assert.False(handler.CanHandle("Experience"));
    }

    [Fact]
    public void StatusSnapshotExtractsExperienceAvailableAfterAndRepeatableQuests()
    {
        var tempDirectory = CreateTempDirectory("nqt-status-snapshot");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);

        const string directQuestId = "aaaaaaaaaaaaaaaaaaaaaaa1";
        const string prereqOneId = "aaaaaaaaaaaaaaaaaaaaaaa2";
        const string prereqTwoId = "aaaaaaaaaaaaaaaaaaaaaaa3";
        const string derivedQuestId = "aaaaaaaaaaaaaaaaaaaaaaa4";
        const string startedQuestId = "aaaaaaaaaaaaaaaaaaaaaaa5";
        const string dailyQuestId = "bbbbbbbbbbbbbbbbbbbbbbb1";
        const string weeklyQuestId = "bbbbbbbbbbbbbbbbbbbbbbb2";
        const string scavQuestId = "bbbbbbbbbbbbbbbbbbbbbbb3";
        const string dailyCounterId = "ccccccccccccccccccccccc1";
        const string dailyKillLeafId = "ccccccccccccccccccccccc2";
        const string dailyLocationId = "ccccccccccccccccccccccc3";
        const string weeklyHandoverId = "ddddddddddddddddddddddd1";
        const string scavExitId = "eeeeeeeeeeeeeeeeeeeeeee1";

        try
        {
            var traders = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader { Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
                [new MongoId(TherapistId)] = new Trader { Base = new TraderBase { Id = new MongoId(TherapistId), Nickname = "Therapist" }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            };
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{PraporId} Nickname"] = "Prapor",
                    [$"{TherapistId} Nickname"] = "Therapist",
                    ["bigmap"] = "Customs",
                    [$"{ItemTplA} Name"] = "Salewa first aid kit",
                    [$"{ItemTplB} Name"] = "Tushonka",
                }
            };
            var (localeCatalog, displayNameResolver, _) = CreateLocalizationStack(traders, localesByCode);
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var rewardExtractor = new QuestIndexRewardExtractor(
                displayNameResolver,
                traderLocale,
                hideoutLocale,
                new SkillDisplayNameResolver(displayNameResolver));
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);

            var pmc = new PmcData
            {
                Info = new SptInfo
                {
                    Nickname = "NyxTester",
                    Side = "Usec",
                    Level = 33,
                    Experience = 1_234_567,
                },
                Quests =
                [
                    new SptQuestStatus
                    {
                        QId = new MongoId(directQuestId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.AvailableAfter,
                        AvailableAfter = 1_700_005_000L,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(prereqOneId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new Dictionary<QuestStatusEnum, double>
                        {
                            [QuestStatusEnum.Started] = 1_700_000_000d,
                            [QuestStatusEnum.Success] = 1_700_001_000d,
                        },
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(prereqTwoId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.Success,
                        StatusTimers = new Dictionary<QuestStatusEnum, double>
                        {
                            [QuestStatusEnum.AvailableForFinish] = 1_700_002_000d,
                            [QuestStatusEnum.Success] = 1_700_003_000d,
                        },
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(derivedQuestId),
                        StartTime = 0L,
                        Status = QuestStatusEnum.AvailableAfter,
                        AvailableAfter = null,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(startedQuestId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.Started,
                        AvailableAfter = 1_700_009_000L,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(dailyQuestId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.Started,
                        StatusTimers = [],
                    },
                    new SptQuestStatus
                    {
                        QId = new MongoId(weeklyQuestId),
                        StartTime = 1_700_000_000L,
                        Status = QuestStatusEnum.Started,
                        CompletedConditions = [weeklyHandoverId],
                        StatusTimers = [],
                    },
                ],
                TaskConditionCounters = new Dictionary<MongoId, TaskConditionCounter>
                {
                    [new MongoId(dailyCounterId)] = new TaskConditionCounter
                    {
                        Id = new MongoId(dailyCounterId),
                        Value = 4,
                    },
                },
                RepeatableQuests =
                [
                    new PmcDataRepeatableQuest
                    {
                        Name = "Daily",
                        EndTime = 1_700_100_000L,
                        ChangeRequirement = [],
                        ActiveQuests =
                        [
                            CreateRepeatableQuest(
                                dailyQuestId,
                                PraporId,
                                "Daily Customs Hunt",
                                "bigmap",
                                QuestTypeEnum.Elimination,
                                [
                                    new QuestCondition
                                    {
                                        Id = new MongoId(dailyCounterId),
                                        DynamicLocale = false,
                                        ConditionType = "CounterCreator",
                                        Value = 10d,
                                        Counter = new QuestConditionCounter
                                        {
                                            Id = dailyCounterId,
                                            Conditions =
                                            [
                                                new QuestConditionCounterCondition
                                                {
                                                    Id = new MongoId(dailyKillLeafId),
                                                    ConditionType = "Kills",
                                                    Target = new ListOrT<string>(null!, "Savage"),
                                                },
                                                new QuestConditionCounterCondition
                                                {
                                                    Id = new MongoId(dailyLocationId),
                                                    ConditionType = "Location",
                                                    Target = new ListOrT<string>(["bigmap"], null!),
                                                },
                                            ]
                                        }
                                    }
                                ],
                                [
                                    new Reward { Type = RewardType.Experience, Value = 4500d, Target = string.Empty },
                                    new Reward { Type = RewardType.TraderStanding, Value = 0.02d, Target = PraporId },
                                    new Reward
                                    {
                                        Type = RewardType.Item,
                                        Value = 2d,
                                        Items =
                                        [
                                            new Item
                                            {
                                                Id = new MongoId("fffffffffffffffffffffff1"),
                                                Template = new MongoId(ItemTplA),
                                                Upd = new Upd { StackObjectsCount = 2 }
                                            }
                                        ]
                                    },
                                ])
                        ]
                    },
                    new PmcDataRepeatableQuest
                    {
                        Name = "Weekly",
                        EndTime = 1_700_500_000L,
                        ChangeRequirement = [],
                        ActiveQuests =
                        [
                            CreateRepeatableQuest(
                                weeklyQuestId,
                                TherapistId,
                                "Weekly Supply Delivery",
                                "any",
                                QuestTypeEnum.Completion,
                                [
                                    new QuestCondition
                                    {
                                        Id = new MongoId(weeklyHandoverId),
                                        DynamicLocale = false,
                                        ConditionType = "HandoverItem",
                                        Target = new ListOrT<string>([ItemTplA], null!),
                                        Value = 3d,
                                        OnlyFoundInRaid = true,
                                    }
                                ],
                                [
                                    new Reward { Type = RewardType.Experience, Value = 12000d, Target = string.Empty },
                                ])
                        ]
                    },
                    new PmcDataRepeatableQuest
                    {
                        Name = "Daily_Savage",
                        EndTime = 1_700_200_000L,
                        ChangeRequirement = [],
                        ActiveQuests =
                        [
                            CreateRepeatableQuest(
                                scavQuestId,
                                PraporId,
                                "Scav Extraction Run",
                                "any",
                                QuestTypeEnum.Exploration,
                                [
                                    new QuestCondition
                                    {
                                        Id = new MongoId(scavExitId),
                                        DynamicLocale = false,
                                        ConditionType = "ExitStatus",
                                        Target = new ListOrT<string>(["Survived"], null!),
                                    }
                                ],
                                [],
                                sptStatus: QuestStatusEnum.Started)
                        ]
                    },
                ],
            };

            var tree = new QuestTreeIndexResponseDto(
                ApiVersion: "1.0.0",
                IndexVersion: "idx-status-test",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new QuestTreeIndexStatsDto(1, 5, 0, 0),
                Traders:
                [
                    new QuestTreeTraderDto(
                        PraporId,
                        "Prapor",
                        [
                            CreateBranch(directQuestId, PraporId),
                            CreateBranch(prereqOneId, PraporId),
                            CreateBranch(prereqTwoId, PraporId),
                            CreateBranch(
                                derivedQuestId,
                                PraporId,
                                unlockedBy:
                                [
                                    new QuestLinkDtoV2("OnComplete", prereqOneId, derivedQuestId, PraporId, [(int)Core.Models.QuestStatus.Success], availableAfterSeconds: 3600),
                                    new QuestLinkDtoV2("OnAcceptOrComplete", prereqTwoId, derivedQuestId, PraporId, [(int)Core.Models.QuestStatus.AvailableForFinish, (int)Core.Models.QuestStatus.Success], availableAfterSeconds: 7200),
                                ]),
                            CreateBranch(startedQuestId, PraporId),
                        ])
                ]);

            var (profileResolver, _) = CreateProfileResolver(
                logger,
                CreateProfile(ProfileAId, pmc));
            var questIndexProvider = CreatePrepopulatedQuestIndexProvider(
                tree,
                tempDirectory,
                jsonUtil,
                assigner,
                mapLocale,
                traderLocale,
                hideoutLocale,
                rewardExtractor,
                displayNameResolver,
                logger);

            var statusProvider = new ProfileQuestStatusSnapshotProvider(
                profileResolver,
                questIndexProvider,
                new QuestStatusVersionCache(),
                new QuestBoardSnapshotCache(),
                jsonUtil,
                assigner,
                displayNameResolver,
                traderLocale,
                rewardExtractor,
                mapLocale,
                logger);

            var version = statusProvider.BuildStatusVersion(ProfileAId);
            Assert.Equal(1_234_567L, version.Profile.Experience);

            var snapshot = statusProvider.BuildStatusSnapshot(ProfileAId);
            Assert.Equal(1_234_567L, snapshot.Profile.Experience);

            var questsById = snapshot.Quests.ToDictionary(q => q.QuestId, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(1_700_005_000L, questsById[directQuestId].AvailableAfterUnlockUnix);
            Assert.Equal(1_700_010_200L, questsById[derivedQuestId].AvailableAfterUnlockUnix);
            Assert.Null(questsById[startedQuestId].AvailableAfterUnlockUnix);

            Assert.NotNull(snapshot.RepeatableQuests);
            Assert.Equal(3, snapshot.RepeatableQuests!.Count);

            var daily = Assert.Single(snapshot.RepeatableQuests, q => q.Category == "daily");
            Assert.Equal(dailyQuestId, daily.QuestId);
            Assert.Equal("Prapor", daily.TraderName);
            Assert.Equal("Daily Customs Hunt", daily.Title);
            Assert.Equal(Core.Models.QuestStatus.Started, daily.Status);
            Assert.Equal(1_700_100_000L, daily.EndTimeUnix);
            Assert.Equal(4500, daily.XpReward);
            Assert.Contains(daily.Rewards, r => r.Type == "Experience" && r.Amount == 4500);
            Assert.Contains(daily.Rewards, r => r.Type == "TraderStanding" && r.TargetTraderId == PraporId && r.StandingDelta == 0.02d);
            Assert.Contains(daily.Rewards, r => r.Type == "Item" && r.SourceItemTpl == ItemTplA && r.Amount == 2);

            var dailyObj = Assert.Single(daily.Objectives);
            Assert.Equal("Kills", dailyObj.ConditionType);
            Assert.Equal(10, dailyObj.RequiredCount);
            Assert.Equal(4, dailyObj.CurrentCount);
            Assert.Equal(ObjectiveProgressState.InProgress, dailyObj.State);
            Assert.Equal("bigmap", dailyObj.Map?.Id);
            Assert.Equal("Customs", dailyObj.Map?.Name);

            var weekly = Assert.Single(snapshot.RepeatableQuests, q => q.Category == "weekly");
            Assert.Equal("Therapist", weekly.TraderName);
            Assert.Equal(12000, weekly.XpReward);
            var weeklyObj = Assert.Single(weekly.Objectives);
            Assert.Equal("HandoverItem", weeklyObj.ConditionType);
            Assert.Equal(ObjectiveProgressState.Complete, weeklyObj.State);
            Assert.Equal(3, weeklyObj.CurrentCount);
            Assert.Equal(["Salewa first aid kit"], Assert.Single(weeklyObj.RequiredItems!).TargetItemLabels);

            var scav = Assert.Single(snapshot.RepeatableQuests, q => q.Category == "scav");
            Assert.Equal(Core.Models.QuestStatus.Started, scav.Status);
            var scavObj = Assert.Single(scav.Objectives);
            Assert.Equal("ExitStatus", scavObj.ConditionType);
            Assert.Equal(MapConstants.AnyLocationId, scavObj.Map?.Id);
            Assert.Equal(ObjectiveProgressState.InProgress, scavObj.State);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void ComputeStatusVersionInvalidatesOnExperienceAvailableAfterAndRepeatableChanges()
    {
        var keys = new QuestStatusVersionKeys(
            new HashSet<string>(["quest-a"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["cond-a"], StringComparer.OrdinalIgnoreCase));

        var baseRepeatable = CreateRepeatableDto("rep-1", "daily", currentCount: 1);

        var baseline = ComputeVersion(
            keys,
            experience: 1000L,
            availableAfterUnlockUnixByQuestId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = 1_700_000_500L
            },
            repeatableQuests: [baseRepeatable]);

        var untrackedAvailableAfter = ComputeVersion(
            keys,
            experience: 1000L,
            availableAfterUnlockUnixByQuestId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = 1_700_000_500L,
                ["quest-untracked"] = 1_700_009_999L
            },
            repeatableQuests: [baseRepeatable]);
        Assert.Equal(baseline, untrackedAvailableAfter);

        var xpChanged = ComputeVersion(
            keys,
            experience: 1500L,
            availableAfterUnlockUnixByQuestId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = 1_700_000_500L
            },
            repeatableQuests: [baseRepeatable]);
        Assert.NotEqual(baseline, xpChanged);

        var availableAfterChanged = ComputeVersion(
            keys,
            experience: 1000L,
            availableAfterUnlockUnixByQuestId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = 1_700_000_999L
            },
            repeatableQuests: [baseRepeatable]);
        Assert.NotEqual(baseline, availableAfterChanged);

        var repeatableCountChanged = ComputeVersion(
            keys,
            experience: 1000L,
            availableAfterUnlockUnixByQuestId: new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = 1_700_000_500L
            },
            repeatableQuests: [CreateRepeatableDto("rep-1", "daily", currentCount: 2)]);
        Assert.NotEqual(baseline, repeatableCountChanged);
    }

    [Fact]
    public void ItemTemplateCatalogWalksInheritanceCategoriesAndGuardsCycles()
    {
        const string rootCategoryId = "500000000000000000000001";
        const string subCategoryId = "500000000000000000000002";
        const string leafItemId = "500000000000000000000003";
        const string cycleAId = "500000000000000000000004";
        const string cycleBId = "500000000000000000000005";
        const string selfCycleId = "500000000000000000000006";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(rootCategoryId)] = new TemplateItem { Id = new MongoId(rootCategoryId), Properties = null! };
        templates.Items[new MongoId(subCategoryId)] = new TemplateItem { Id = new MongoId(subCategoryId), Parent = new MongoId(rootCategoryId), Properties = null! };
        templates.Items[new MongoId(leafItemId)] = new TemplateItem { Id = new MongoId(leafItemId), Parent = new MongoId(subCategoryId), Properties = null! };
        templates.Items[new MongoId(cycleAId)] = new TemplateItem { Id = new MongoId(cycleAId), Parent = new MongoId(cycleBId), Properties = null! };
        templates.Items[new MongoId(cycleBId)] = new TemplateItem { Id = new MongoId(cycleBId), Parent = new MongoId(cycleAId), Properties = null! };
        templates.Items[new MongoId(selfCycleId)] = new TemplateItem { Id = new MongoId(selfCycleId), Parent = new MongoId(selfCycleId), Properties = null! };

        var catalog = new SptItemTemplateCatalog(templates);

        var chain = catalog.GetAncestorChain($" {leafItemId.ToUpperInvariant()} ");
        Assert.Equal([leafItemId, subCategoryId, rootCategoryId], chain);
        Assert.Same(chain, catalog.GetAncestorChain(leafItemId));

        Assert.True(catalog.IsInCategory(leafItemId, rootCategoryId));
        Assert.True(catalog.IsInCategory(leafItemId, $" {subCategoryId.ToUpperInvariant()} "));
        Assert.True(catalog.IsInCategory(leafItemId, leafItemId));
        Assert.False(catalog.IsInCategory(leafItemId, cycleAId));
        Assert.False(catalog.IsInCategory(leafItemId, " "));

        var cycleChain = catalog.GetAncestorChain(cycleAId);
        Assert.Equal([cycleAId, cycleBId], cycleChain);
        Assert.True(catalog.IsInCategory(cycleAId, cycleBId));
        Assert.False(catalog.IsInCategory(cycleAId, rootCategoryId));

        var selfCycleChain = catalog.GetAncestorChain(selfCycleId);
        Assert.Equal([selfCycleId], selfCycleChain);
        Assert.Empty(catalog.GetAncestorChain("not-a-mongo-id"));
    }

    [Fact]
    public void RequiredItemsTracksWeaponAssemblyRepeatablesAndAggregatesCategoryCounts()
    {
        const string rootCategoryId = "600000000000000000000001";
        const string subCategoryId = "600000000000000000000002";
        const string emptyCategoryId = "600000000000000000000003";
        const string otherCategoryId = "600000000000000000000004";
        const string childItemA = "610000000000000000000001";
        const string childItemB = "610000000000000000000002";
        const string unrelatedItem = "610000000000000000000003";
        const string weaponTpl = "620000000000000000000001";
        const string modTplA = "620000000000000000000002";
        const string modTplB = "620000000000000000000003";
        const string repHandoverTpl = "630000000000000000000001";
        const string repWeaponTpl = "630000000000000000000002";
        const string repModTpl = "630000000000000000000003";
        const string inactiveRepTpl = "630000000000000000000004";

        var templates = CreateEmptyTemplateTable();
        templates.Items[new MongoId(rootCategoryId)] = new TemplateItem { Id = new MongoId(rootCategoryId), Properties = null! };
        templates.Items[new MongoId(subCategoryId)] = new TemplateItem { Id = new MongoId(subCategoryId), Parent = new MongoId(rootCategoryId), Properties = null! };
        templates.Items[new MongoId(emptyCategoryId)] = new TemplateItem { Id = new MongoId(emptyCategoryId), Properties = null! };
        templates.Items[new MongoId(otherCategoryId)] = new TemplateItem { Id = new MongoId(otherCategoryId), Properties = null! };
        templates.Items[new MongoId(childItemA)] = new TemplateItem { Id = new MongoId(childItemA), Parent = new MongoId(subCategoryId), Properties = null! };
        templates.Items[new MongoId(childItemB)] = new TemplateItem { Id = new MongoId(childItemB), Parent = new MongoId(rootCategoryId), Properties = null! };
        templates.Items[new MongoId(unrelatedItem)] = new TemplateItem { Id = new MongoId(unrelatedItem), Parent = new MongoId(otherCategoryId), Properties = null! };

        var itemCatalog = new SptItemTemplateCatalog(templates);

        var weaponObjective = new QuestConditionNodeDto(
            ObjectiveId: "q-gunsmith:c1",
            ConditionId: "c1",
            RootConditionId: "c1",
            QuestId: "q-gunsmith",
            Map: null,
            QuestType: "WeaponAssembly",
            TargetQuestId: null,
            ConditionText: null,
            RequiredCount: 1,
            RequiredItems: null,
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: [],
            WeaponAssembly: new QuestWeaponAssemblyRequirementDto(
                TargetItemTpls: [weaponTpl],
                ContainsItemTpls: [modTplA, modTplB],
                RequiredCategoryIds: [rootCategoryId, emptyCategoryId],
                Durability: null,
                Ergonomics: null,
                Recoil: null,
                MagazineCapacity: null,
                Weight: null,
                Width: null,
                Height: null,
                BaseAccuracy: null,
                EffectiveDistance: null,
                MuzzleVelocity: null,
                EmptyTacticalSlot: null));

        var nestedHandoverObjective = new QuestConditionNodeDto(
            ObjectiveId: "q-handover:c2",
            ConditionId: "c2",
            RootConditionId: "c2",
            QuestId: "q-handover",
            Map: null,
            QuestType: "HandoverItem",
            TargetQuestId: null,
            ConditionText: null,
            RequiredCount: 1,
            RequiredItems:
            [
                new QuestItemRequirementDto([ItemTplA], null, 1, false, "Exact", IsQuestItem: false),
                new QuestItemRequirementDto([ItemTplB], null, 1, false, "Exact", IsQuestItem: true),
            ],
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        var tree = new QuestTreeIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: "idx-items-test",
            GeneratedAtUtc: "2026-01-01T00:00:00Z",
            BuildDurationMs: 1,
            Stats: new QuestTreeIndexStatsDto(1, 2, 2, 0),
            Traders:
            [
                new QuestTreeTraderDto(
                    PraporId,
                    "Prapor",
                    [
                        CreateBranch("q-gunsmith", PraporId, objectives: [weaponObjective]),
                        CreateBranch("q-handover", PraporId, objectives: [nestedHandoverObjective]),
                    ])
            ]);

        var relevant = ProfileRequiredItemInventorySnapshotProvider.ExtractRelevantTemplateIds(tree);
        Assert.Equal(
            [ItemTplA, weaponTpl, modTplA, modTplB],
            relevant.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(ItemTplB, relevant);
        Assert.DoesNotContain(rootCategoryId, relevant);

        var requiredCategories = ProfileRequiredItemInventorySnapshotProvider.ExtractRequiredCategoryIds(tree);
        Assert.Equal(
            [rootCategoryId, emptyCategoryId],
            requiredCategories.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase));

        var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "Nyx", Side = "Usec", Level = 15, Experience = 50_000 },
            RepeatableQuests =
            [
                new PmcDataRepeatableQuest
                {
                    Name = "Daily",
                    ChangeRequirement = [],
                    ActiveQuests =
                    [
                        CreateRepeatableQuest(
                            "700000000000000000000001",
                            PraporId,
                            "Daily Items & Gunsmith",
                            "any",
                            QuestTypeEnum.Completion,
                            [
                                new QuestCondition
                                {
                                    Id = new MongoId("710000000000000000000001"),
                                    DynamicLocale = false,
                                    ConditionType = "HandoverItem",
                                    Target = new ListOrT<string>([repHandoverTpl], null!),
                                    Value = 2d,
                                },
                                new QuestCondition
                                {
                                    Id = new MongoId("710000000000000000000002"),
                                    DynamicLocale = false,
                                    ConditionType = "WeaponAssembly",
                                    Target = new ListOrT<string>([repWeaponTpl], null!),
                                    ContainsItems = [repModTpl],
                                },
                            ],
                            [])
                    ],
                    InactiveQuests =
                    [
                        CreateRepeatableQuest(
                            "700000000000000000000002",
                            PraporId,
                            "Inactive Quest",
                            "any",
                            QuestTypeEnum.Completion,
                            [
                                new QuestCondition
                                {
                                    Id = new MongoId("710000000000000000000003"),
                                    DynamicLocale = false,
                                    ConditionType = "HandoverItem",
                                    Target = new ListOrT<string>([inactiveRepTpl], null!),
                                    Value = 1d,
                                }
                            ],
                            [])
                    ]
                }
            ]
        };

        var withRepeatables = new HashSet<string>(relevant, StringComparer.OrdinalIgnoreCase);
        ProfileRequiredItemInventorySnapshotProvider.AddRepeatableTemplateIds(pmc, withRepeatables, jsonUtil);
        Assert.Contains(repHandoverTpl, withRepeatables);
        Assert.Contains(repWeaponTpl, withRepeatables);
        Assert.Contains(repModTpl, withRepeatables);
        Assert.DoesNotContain(inactiveRepTpl, withRepeatables);

        var inventoryItems = new object[]
        {
            new TestInventoryItem { Tpl = childItemA, Upd = new TestInventoryUpdate { StackObjectsCount = 2, SpawnedInSession = true } },
            new TestInventoryItem { Tpl = childItemA, Upd = new TestInventoryUpdate { StackObjectsCount = 3, SpawnedInSession = false } },
            new TestInventoryItem { Tpl = childItemB, Upd = new TestInventoryUpdate { StackObjectsCount = 1, SpawnedInSession = true } },
            new TestInventoryItem { Tpl = unrelatedItem, Upd = new TestInventoryUpdate { StackObjectsCount = 10, SpawnedInSession = true } },
        };

        var categoryCounts = ProfileRequiredItemInventorySnapshotProvider.CountRequiredCategories(
            inventoryItems,
            requiredCategories,
            itemCatalog);

        Assert.Equal(2, categoryCounts.Count);
        Assert.Equal(new RequiredItemCategoryCountDto(Total: 6, Fir: 3), categoryCounts[rootCategoryId]);
        Assert.Equal(new RequiredItemCategoryCountDto(Total: 0, Fir: 0), categoryCounts[emptyCategoryId]);

        var profileDto = new QuestStatusProfileDto(ProfileAId, "Nyx", "Usec", 15, 50_000L);
        var versionBefore = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profileDto,
            tree.IndexVersion,
            withRepeatables,
            [],
            categoryCounts);
        var changedCounts = new Dictionary<string, RequiredItemCategoryCountDto>(categoryCounts, StringComparer.OrdinalIgnoreCase)
        {
            [rootCategoryId] = new RequiredItemCategoryCountDto(Total: 6, Fir: 4),
        };
        var versionAfter = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profileDto,
            tree.IndexVersion,
            withRepeatables,
            [],
            changedCounts);
        Assert.NotEqual(versionBefore, versionAfter);

        // End-to-end provider build verifies active repeatable tracking + categoryCounts inclusion.
        var tempDirectory = CreateTempDirectory("nqt-req-items-e2e");
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        try
        {
            var (_, displayNameResolver, localeCatalog) = CreateLocalizationStack(new TradersTable());
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var rewardExtractor = new QuestIndexRewardExtractor(
                displayNameResolver,
                traderLocale,
                hideoutLocale,
                new SkillDisplayNameResolver(displayNameResolver));
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);
            var questIndexProvider = CreatePrepopulatedQuestIndexProvider(
                tree,
                tempDirectory,
                jsonUtil,
                assigner,
                mapLocale,
                traderLocale,
                hideoutLocale,
                rewardExtractor,
                displayNameResolver,
                logger);
            var (profileResolver, _) = CreateProfileResolver(logger, CreateProfile(ProfileAId, pmc));
            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
                Settings = null!,
                Qte = []
            };
            var snapshotProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                questIndexProvider,
                new ProfileInventoryCounter(),
                new HideoutCatalogFileService(hideout, jsonUtil),
                new QuestBoardSnapshotCache(),
                itemCatalog,
                jsonUtil);

            var response = snapshotProvider.Build(ProfileAId);
            Assert.Equal(withRepeatables.Count, response.TrackedTemplateCount);
            Assert.NotNull(response.CategoryCounts);
            Assert.Equal(new RequiredItemCategoryCountDto(0, 0), response.CategoryCounts![rootCategoryId]);
            Assert.Equal(new RequiredItemCategoryCountDto(0, 0), response.CategoryCounts[emptyCategoryId]);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    private static string ComputeVersion(
        QuestStatusVersionKeys keys,
        long experience,
        IReadOnlyDictionary<string, long> availableAfterUnlockUnixByQuestId,
        IReadOnlyList<RepeatableQuestDto> repeatableQuests)
        => ProfileQuestStatusSnapshotProvider.ComputeStatusVersion(
            keys,
            profileId: ProfileAId,
            nickname: "Nyx",
            side: "Usec",
            level: 33,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, Core.Models.QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = Core.Models.QuestStatus.AvailableAfter
            },
            completedByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounters: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            indexVersion: "idx",
            experience: experience,
            availableAfterUnlockUnixByQuestId: availableAfterUnlockUnixByQuestId,
            repeatableQuests: repeatableQuests);

    private static RepeatableQuestDto CreateRepeatableDto(string questId, string category, int currentCount)
        => new(
            QuestId: questId,
            Category: category,
            TraderId: PraporId,
            TraderName: "Prapor",
            Title: "Daily Task",
            Status: Core.Models.QuestStatus.Started,
            EndTimeUnix: 1_700_100_000L,
            XpReward: 1000,
            Rewards: [],
            Objectives:
            [
                new RepeatableQuestObjectiveDto(
                    ObjectiveId: $"{questId}:c1",
                    ConditionId: "c1",
                    ConditionType: "Kills",
                    Text: "Eliminate 5 Scavs",
                    Map: null,
                    RequiredCount: 5,
                    CurrentCount: currentCount,
                    State: ObjectiveProgressState.InProgress)
            ]);

    private static QuestIndexProvider CreatePrepopulatedQuestIndexProvider(
        QuestTreeIndexResponseDto tree,
        string tempDirectory,
        JsonUtil jsonUtil,
        ObjectiveMapAssigner assigner,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        HideoutLocaleResolver hideoutLocale,
        QuestIndexRewardExtractor rewardExtractor,
        SptDisplayNameResolver displayNameResolver,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        var runtimeState = new QuestIndexRuntimeState();
        var builder = new QuestIndexBuilder(
            jsonUtil: jsonUtil,
            profileSelection: null!,
            questVisibility: new QuestVisibilityStore(logger, IOPath.Combine(tempDirectory, "quest-visibility.json")),
            seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
            questConfig: null!,
            objectiveMapAssigner: assigner,
            eventQuestCatalogFile: new EventQuestCatalogFileService(logger, CreateEmptyQuestConfig()),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            questAssortUnlockIndex: null!,
            questServiceUnlockIndex: null!,
            hideoutLocale: hideoutLocale,
            questProductionUnlockIndex: null!,
            questSourceReader: null!,
            rewardExtractor: rewardExtractor,
            logger: logger,
            displayNameResolver: displayNameResolver);

        var buildCache = new QuestIndexBuildCache(runtimeState, builder, logger);
        var buildPipeline = new QuestIndexBuildPipeline(buildCache, runtimeState, builder, null!, logger, null!);
        var warmupService = new QuestIndexWarmupService(runtimeState, buildPipeline, buildCache, logger);
        var provider = new QuestIndexProvider(runtimeState, null!, buildPipeline, warmupService, displayNameResolver);

        var indexDto = new QuestIndexResponseDto(
            ApiVersion: "1.0.0",
            IndexVersion: tree.IndexVersion,
            GeneratedAtUtc: tree.GeneratedAtUtc,
            BuildDurationMs: 0,
            Stats: new QuestIndexStatsDto(tree.Stats.QuestCount, 0, tree.Stats.LeafCount),
            Quests: []);
        var diagnostics = new ConditionDiagnosticsResponseDto(
            tree.GeneratedAtUtc,
            new MapCatalogDiagnosticsDto(false, null, 0),
            [],
            new Dictionary<string, int>(),
            new MapResolutionStatsDto(0, 0, 0, 0, 0, 0, [], []));
        var minLevelDiagnostics = new MinLevelDiagnosticsResponseDto(tree.GeneratedAtUtc, 79, 0, []);

        runtimeState.StoreSuccessfulBuild(
            indexDto,
            contentHash: tree.IndexVersion,
            filterSignature: builder.GetCurrentFilterSignature(),
            diagnostics,
            minLevelDiagnostics);
        runtimeState.StoreTree(tree, contentHash: tree.IndexVersion);

        return provider;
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

    private static SptProfile CreateProfile(string profileId, string nickname, string side, int level, int experience = 0)
        => CreateProfile(
            profileId,
            new SptInfo
            {
                Nickname = nickname,
                Side = side,
                Level = level,
                Experience = experience,
            });

    private static SptProfile CreateProfile(string profileId, SptInfo info)
        => CreateProfile(profileId, new PmcData { Info = info });

    private static SptProfile CreateProfile(string profileId, PmcData pmc)
        => new()
        {
            ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
            CharacterData = new Characters { PmcData = pmc },
        };

    private static QuestBranchDto CreateBranch(
        string questId,
        string traderId,
        IReadOnlyList<QuestLinkDtoV2>? unlockedBy = null,
        IReadOnlyList<QuestConditionNodeDto>? objectives = null)
        => new(
            QuestId: questId,
            QuestName: questId,
            Title: questId,
            TraderId: traderId,
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Success",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: unlockedBy ?? [],
            LinkedOtherTraderQuests: [],
            Objectives: objectives ?? [],
            FailConditions: [],
            FailRules: []);

    private static RepeatableQuest CreateRepeatableQuest(
        string questId,
        string traderId,
        string name,
        string location,
        QuestTypeEnum questType,
        List<QuestCondition> availableForFinish,
        List<Reward> successRewards,
        QuestStatusEnum? sptStatus = null)
        => new()
        {
            Id = new MongoId(questId),
            CanShowNotificationsInGame = false,
            Conditions = new QuestConditionTypes
            {
                Started = [],
                AvailableForStart = [],
                AvailableForFinish = availableForFinish,
                Success = [],
                Fail = [],
            },
            Description = string.Empty,
            FailMessageText = string.Empty,
            Name = name,
            Note = string.Empty,
            TraderId = new MongoId(traderId),
            Location = location,
            Image = string.Empty,
            Type = questType,
            IsKey = false,
            Restartable = true,
            InstantComplete = false,
            SecretQuest = false,
            StartedMessageText = string.Empty,
            SuccessMessageText = string.Empty,
            DeclinePlayerMessage = string.Empty,
            CompletePlayerMessage = string.Empty,
            Status = (QuestStatusEnum)0,
            ChangeQuestMessageText = string.Empty,
            Side = "Pmc",
            ProgressSource = "eft",
            RankingModes = [],
            GameModes = [],
            ArenaLocations = [],
            ChangeCost = [],
            Rewards = new Dictionary<string, List<Reward>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Success"] = successRewards
            },
            SptStatus = sptStatus,
        };

    private static (SptLocaleCatalog LocaleCatalog, SptDisplayNameResolver DisplayNameResolver, SptLocaleCatalog RawCatalog) CreateLocalizationStack(
        TradersTable traders,
        Dictionary<string, Dictionary<string, string>>? localesByCode = null)
    {
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();

        var global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase);
        if (localesByCode is not null)
        {
            foreach (var (code, entries) in localesByCode)
            {
                var dict = new GlobalLocaleDictionary();
                foreach (var (k, v) in entries)
                {
                    dict[k] = v;
                }

                global[code] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true);
            }
        }

        var localeTable = new LocaleTable
        {
            Global = global,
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
        var templates = new SptItemTemplateCatalog(CreateEmptyTemplateTable());
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var questLocale = new QuestLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            questLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback),
            new LocaleDiagnosticsService(localeCatalog, questLocale));

        return (localeCatalog, displayNameResolver, localeCatalog);
    }

    private static TraderLoyaltyLevel CreateLoyaltyLevel(int minLevel, long minSalesSum, double minStanding)
        => new()
        {
            BuyPriceCoefficient = 1d,
            ExchangePriceCoefficient = 1d,
            HealPriceCoefficient = 1d,
            InsurancePriceCoefficient = 1d,
            MinLevel = minLevel,
            MinSalesSum = minSalesSum,
            MinStanding = minStanding,
            RepairPriceCoefficient = 1d,
        };

    private static GlobalTable CreateGlobalTable(params int[] expDeltas)
        => new()
        {
            Configuration = new GlobalConfig
            {
                MaxMatchingTimeInSeconds = 0,
                Mastering = [],
                ArenaEftTransferSettings = null!,
                Health = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RepairSettings = null!,
                CoopSettings = null!,
                PveSettings = null!,
                ExtensionsSettings = null!,
                BattlePassUniversalDocument = null!,
                FinalConsequenceSettings = [],
                FinalMissionSettings = null!,
                KolotunSettings = null!,
                MatchMakerEstimateSettings = null!,
                PasscodeSettings = null!,
                SteamStatusSettings = null!,
                Tutorial = null!,
                WishlistSettings = null!,
                GroupQuestSetting = null!,
                Exp = new ExpGlobals
                {
                    ExperienceByGameEditionMultiplier = [],
                    ExperienceForLevelOneDogtag = 0,
                    ExperienceForLockedDoorBreach = 0,
                    ExperienceForLockedDoorOpen = 0,
                    Heal = null!,
                    Kill = null!,
                    LootAttempts = [],
                    MatchEnd = null!,
                    TriggerMult = 1d,
                    Level = new ExperienceLevel
                    {
                        ClanLevel = 0,
                        Mastering1 = 0,
                        Mastering2 = 0,
                        SavageLevel = 0,
                        TradeLevel = 0,
                        ExperienceTable = expDeltas.Select(static xp => new ExperienceTable { Experience = xp }).ToArray(),
                    }
                }
            },
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            InventoryTarcoinMigrationProdAllowedAids = [],
        };

    private static TemplateTable CreateEmptyTemplateTable()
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

    private static QuestConfig CreateEmptyQuestConfig()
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
            LocationIdMap = []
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

    private static string CreateTempDirectory(string prefix)
    {
        var path = IOPath.Combine(IOPath.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class TestInventoryItem
    {
        public string Tpl { get; init; } = string.Empty;

        public TestInventoryUpdate? Upd { get; init; }
    }

    private sealed class TestInventoryUpdate
    {
        public int StackObjectsCount { get; init; }

        public bool SpawnedInSession { get; init; }
    }
}
