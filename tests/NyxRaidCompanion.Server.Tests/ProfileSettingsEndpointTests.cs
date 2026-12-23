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
}
