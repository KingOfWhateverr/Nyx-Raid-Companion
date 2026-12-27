using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ProfileSettingsEndpointTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";
    private const string UnknownProfileId = "999999999999999999999999";

    [Fact]
    public async Task PinsPostReturnsServiceUnavailableOnAccessDenied()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        await using var services = new ServiceCollection()
            .AddSingleton<PinnedTasksStore>(_ => throw new UnauthorizedAccessException("Access denied"))
            .BuildServiceProvider();
        var context = CreateJsonPostContext(services, """{"pinnedTaskIds":["q1"]}""");

        await RaidBoardSettingsEndpoints.HandlePinsPostAsync(context, logger);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        using var doc = ReadResponseJson(context);
        Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SettingsEndpointsReturn503WhenStoresUnavailableValidateProfileIdTypes400AndUnknownProfiles404AndBound64Profiles()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-settings-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var pinsPath = IOPath.Combine(tempDir.FullName, "pins.json");
            var notesPath = IOPath.Combine(tempDir.FullName, "notes.json");
            File.WriteAllText(pinsPath, "{corrupt-pins");
            File.WriteAllText(notesPath, "{corrupt-notes");

            var corruptPinsStore = new PinnedTasksStore(logger, pinsPath);
            var corruptNotesStore = new TaskNotesStore(notesPath, logger);
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "profile-selection.json"),
                CreateSptProfile(ProfileAId, "Alpha", "Usec", 20, "standard"),
                CreateSptProfile(ProfileBId, "Bravo", "Bear", 25, "edge_of_darkness"));

            await using (var corruptServices = new ServiceCollection()
                .AddSingleton(corruptPinsStore)
                .AddSingleton(corruptNotesStore)
                .AddSingleton(profileResolver)
                .BuildServiceProvider())
            {
                // Corrupt/unreadable stores return HTTP 503 settings_store_unavailable instead of empty 200 OK.
                var pinsGet503 = CreateGetContext(corruptServices, $"?profileId={ProfileAId}");
                await RaidBoardSettingsEndpoints.HandlePinsGetAsync(pinsGet503, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, pinsGet503.Response.StatusCode);
                using (var doc = ReadResponseJson(pinsGet503))
                {
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }

                var notesGet503 = CreateGetContext(corruptServices, $"?profileId={ProfileAId}");
                await RaidBoardSettingsEndpoints.HandleNotesGetAsync(notesGet503, logger);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, notesGet503.Response.StatusCode);
                using (var doc = ReadResponseJson(notesGet503))
                {
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }
            }

            // Use writable stores for input validation.
            var cleanPinsPath = IOPath.Combine(tempDir.FullName, "clean-pins.json");
            var cleanNotesPath = IOPath.Combine(tempDir.FullName, "clean-notes.json");
            var pinsStore = new PinnedTasksStore(logger, cleanPinsPath);
            var notesStore = new TaskNotesStore(cleanNotesPath, logger);

            await using (var services = new ServiceCollection()
                .AddSingleton(pinsStore)
                .AddSingleton(notesStore)
                .AddSingleton(profileResolver)
                .BuildServiceProvider())
            {
                // Non-string / non-null profileId in POST JSON bodies returns HTTP 400 invalid_profile_id.
                foreach (var badProfileValue in new[] { "123", "true", "[]", "{}" })
                {
                    var badPinsPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}},"pinnedTaskIds":["q1"]}""");
                    await RaidBoardSettingsEndpoints.HandlePinsPostAsync(badPinsPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badPinsPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badPinsPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }

                    var badNotesPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}},"taskId":"q1","note":"hi"}""");
                    await RaidBoardSettingsEndpoints.HandleNotesPostAsync(badNotesPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badNotesPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badNotesPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }

                    var badSelectPost = CreateJsonPostContext(
                        services,
                        $$"""{"profileId":{{badProfileValue}}}""");
                    await RaidBoardSettingsEndpoints.HandleProfilePostAsync(badSelectPost, logger);
                    Assert.Equal(StatusCodes.Status400BadRequest, badSelectPost.Response.StatusCode);
                    using (var doc = ReadResponseJson(badSelectPost))
                    {
                        Assert.Equal("invalid_profile_id", doc.RootElement.GetProperty("error").GetString());
                    }
                }

                // Explicit unknown profileId returns HTTP 404 profile_not_found across GET & POST /settings/pins and /settings/notes.
                var unknownPinsGet = CreateGetContext(services, $"?profileId={UnknownProfileId}");
                await RaidBoardSettingsEndpoints.HandlePinsGetAsync(unknownPinsGet, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownPinsGet.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownPinsGet))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownPinsPost = CreateJsonPostContext(
                    services,
                    $$"""{"profileId":"{{UnknownProfileId}}","pinnedTaskIds":["q1"]}""");
                await RaidBoardSettingsEndpoints.HandlePinsPostAsync(unknownPinsPost, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownPinsPost.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownPinsPost))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownNotesGet = CreateGetContext(services, $"?profileId={UnknownProfileId}");
                await RaidBoardSettingsEndpoints.HandleNotesGetAsync(unknownNotesGet, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownNotesGet.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownNotesGet))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                var unknownNotesPost = CreateJsonPostContext(
                    services,
                    $$"""{"profileId":"{{UnknownProfileId}}","taskId":"q1","note":"hello"}""");
                await RaidBoardSettingsEndpoints.HandleNotesPostAsync(unknownNotesPost, logger);
                Assert.Equal(StatusCodes.Status404NotFound, unknownNotesPost.Response.StatusCode);
                using (var doc = ReadResponseJson(unknownNotesPost))
                {
                    Assert.Equal("profile_not_found", doc.RootElement.GetProperty("error").GetString());
                }

                // Locked file on GET returns HTTP 503 settings_store_unavailable.
                pinsStore.SetPinnedTaskIds(ProfileAId, ["q1"]);
                var freshLockedPins = new PinnedTasksStore(logger, cleanPinsPath);
                await using var lockedServices = new ServiceCollection()
                    .AddSingleton(freshLockedPins)
                    .AddSingleton(profileResolver)
                    .BuildServiceProvider();
                using (var exclusive = new FileStream(cleanPinsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var lockedGet = CreateGetContext(lockedServices, $"?profileId={ProfileAId}");
                    await RaidBoardSettingsEndpoints.HandlePinsGetAsync(lockedGet, logger);
                    Assert.Equal(StatusCodes.Status503ServiceUnavailable, lockedGet.Response.StatusCode);
                    using var doc = ReadResponseJson(lockedGet);
                    Assert.Equal("settings_store_unavailable", doc.RootElement.GetProperty("error").GetString());
                }
            }

            // MaxProfiles = 64 cap bounds distinct profiles on both stores while retaining the latest written profile.
            for (var i = 1; i <= 70; i++)
            {
                pinsStore.SetPinnedTaskIds($"profile-{i:D3}", [$"task-{i}"]);
                notesStore.SetNote($"profile-{i:D3}", "task-1", $"note-{i}");
            }

            using (var pinsDoc = JsonDocument.Parse(File.ReadAllText(cleanPinsPath)))
            {
                var persistedProfiles = pinsDoc.RootElement.GetProperty("byProfileId").EnumerateObject().ToList();
                Assert.Equal(PinnedTasksStore.MaxProfiles, persistedProfiles.Count);
                Assert.Contains(persistedProfiles, static p => p.Name == "profile-070");
            }

            using (var notesDoc = JsonDocument.Parse(File.ReadAllText(cleanNotesPath)))
            {
                var persistedProfiles = notesDoc.RootElement.GetProperty("profiles").EnumerateObject().ToList();
                Assert.Equal(TaskNotesStore.MaxProfiles, persistedProfiles.Count);
                Assert.Contains(persistedProfiles, static p => p.Name == "profile-070");
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PinsEndpointsValidateAndPersistPinnedEndingIdAndAchievements()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-pins-ending-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var pinsStore = new PinnedTasksStore(logger, IOPath.Combine(tempDir.FullName, "pins.json"));
            var profileResolver = CreateProfileResolver(
                logger,
                IOPath.Combine(tempDir.FullName, "profile-selection.json"),
                CreateSptProfile(ProfileAId, "Alpha", "Usec", 20, "standard"));

            await using var services = new ServiceCollection()
                .AddSingleton(pinsStore)
                .AddSingleton(profileResolver)
                .BuildServiceProvider();

            // 1. Saving only pinnedEndingId sets initialized: true and persists cleanly
            var setEnding = CreateJsonPostContext(
                services,
                $$"""{"profileId":"{{ProfileAId}}","pinnedEndingId":"68a6e8f1a7455e5e23099ad8"}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(setEnding, logger);
            Assert.Equal(StatusCodes.Status200OK, setEnding.Response.StatusCode);
            using (var doc = ReadResponseJson(setEnding))
            {
                Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("68a6e8f1a7455e5e23099ad8", doc.RootElement.GetProperty("pinnedEndingId").GetString());
            }

            var getAfterSet = CreateGetContext(services, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandlePinsGetAsync(getAfterSet, logger);
            Assert.Equal(StatusCodes.Status200OK, getAfterSet.Response.StatusCode);
            using (var doc = ReadResponseJson(getAfterSet))
            {
                Assert.True(doc.RootElement.GetProperty("initialized").GetBoolean());
                Assert.Equal("68a6e8f1a7455e5e23099ad8", doc.RootElement.GetProperty("pinnedEndingId").GetString());
            }

            // 2. Saving pinnedAchievementIds persists alongside pinnedEndingId
            var setAch = CreateJsonPostContext(
                services,
                $$"""{"profileId":"{{ProfileAId}}","pinnedAchievementIds":["ach-1","ach-2"]}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(setAch, logger);
            Assert.Equal(StatusCodes.Status200OK, setAch.Response.StatusCode);
            using (var doc = ReadResponseJson(setAch))
            {
                var ids = doc.RootElement.GetProperty("pinnedAchievementIds").EnumerateArray().Select(e => e.GetString()!).ToArray();
                Assert.Equal(["ach-1", "ach-2"], ids);
                Assert.Equal("68a6e8f1a7455e5e23099ad8", doc.RootElement.GetProperty("pinnedEndingId").GetString());
            }

            // 3. Clearing pinnedEndingId with null clears it while preserving achievements
            var clearEnding = CreateJsonPostContext(
                services,
                $$"""{"profileId":"{{ProfileAId}}","pinnedEndingId":null}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(clearEnding, logger);
            Assert.Equal(StatusCodes.Status200OK, clearEnding.Response.StatusCode);
            using (var doc = ReadResponseJson(clearEnding))
            {
                Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("pinnedEndingId").ValueKind);
                Assert.Equal(2, doc.RootElement.GetProperty("pinnedAchievementIds").GetArrayLength());
            }

            // 4. Non-string / non-null pinnedEndingId returns HTTP 400 invalid_pinned_ending_id
            foreach (var badEnding in new[] { "123", "true", "[]", "{}" })
            {
                var badPost = CreateJsonPostContext(
                    services,
                    $$"""{"profileId":"{{ProfileAId}}","pinnedEndingId":{{badEnding}}}""");
                await RaidBoardSettingsEndpoints.HandlePinsPostAsync(badPost, logger);
                Assert.Equal(StatusCodes.Status400BadRequest, badPost.Response.StatusCode);
                using var doc = ReadResponseJson(badPost);
                Assert.Equal("invalid_pinned_ending_id", doc.RootElement.GetProperty("error").GetString());
            }

            // 5. Non-string-array pinnedAchievementIds returns HTTP 400 invalid_pinned_achievement_ids
            var badAchPost = CreateJsonPostContext(
                services,
                $$"""{"profileId":"{{ProfileAId}}","pinnedAchievementIds":"not-an-array"}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(badAchPost, logger);
            Assert.Equal(StatusCodes.Status400BadRequest, badAchPost.Response.StatusCode);
            using (var doc = ReadResponseJson(badAchPost))
            {
                Assert.Equal("invalid_pinned_achievement_ids", doc.RootElement.GetProperty("error").GetString());
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
