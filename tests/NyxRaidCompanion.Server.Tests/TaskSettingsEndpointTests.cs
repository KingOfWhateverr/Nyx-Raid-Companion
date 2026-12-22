using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskSettingsEndpointTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";

    [Fact]
    public async Task SettingsEndpointsPreserveInitializedFlagEnforceNoteLimit409AndRejectArrayProfilePayloadWith400()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-a-settings-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var pinsPath = IOPath.Combine(tempDir.FullName, "pins.json");
            var notesPath = IOPath.Combine(tempDir.FullName, "notes.json");
            var pinsStore = new PinnedTasksStore(logger, pinsPath);
            var notesStore = new TaskNotesStore(notesPath, logger);
            var profileResolver = CreateProfileResolver(
                logger, IOPath.Combine(tempDir.FullName, "profileResolver.json"),
                CreateSptProfile(ProfileAId, "Alpha", "Usec", 25, "standard"),
                CreateSptProfile(ProfileBId, "Bravo", "Bear", 30, "edge_of_darkness"));

            var services = new ServiceCollection();
            services.AddSingleton(pinsStore);
            services.AddSingleton(notesStore);
            services.AddSingleton(profileResolver);
            await using var provider = services.BuildServiceProvider();

            // Uninitialized profile initially reports initialized: false for both pins and notes.
            var initialPinsGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandlePinsGetAsync(initialPinsGet, logger);
            using (var doc = ReadResponseJson(initialPinsGet))
            {
                Assert.False(doc.RootElement.GetProperty("initialized").GetBoolean());
            }

            var initialNotesGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandleNotesGetAsync(initialNotesGet, logger);
            using (var doc = ReadResponseJson(initialNotesGet))
            {
                Assert.False(doc.RootElement.GetProperty("initialized").GetBoolean());
            }

            // Initialize pins, then clear all pins -> GET /api/settings/pins still reports initialized: true.
            var initPinsPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedTaskIds":["q1"],"pinnedHideoutTargets":["10:1"],"pinnedCraftIds":["c1"]}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(initPinsPost, logger);
            Assert.Equal(StatusCodes.Status200OK, initPinsPost.Response.StatusCode);

            var clearPinsPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","pinnedTaskIds":[],"pinnedHideoutTargets":[],"pinnedCraftIds":[]}""");
            await RaidBoardSettingsEndpoints.HandlePinsPostAsync(clearPinsPost, logger);
            Assert.Equal(StatusCodes.Status200OK, clearPinsPost.Response.StatusCode);

            var clearedPinsGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandlePinsGetAsync(clearedPinsGet, logger);
            using (var doc = ReadResponseJson(clearedPinsGet))
            {
                Assert.True(doc.RootElement.GetProperty("initialized").GetBoolean());
                Assert.Empty(doc.RootElement.GetProperty("pinnedTaskIds").EnumerateArray());
                Assert.Empty(doc.RootElement.GetProperty("pinnedHideoutTargets").EnumerateArray());
                Assert.Empty(doc.RootElement.GetProperty("pinnedCraftIds").EnumerateArray());
            }

            Assert.True(new PinnedTasksStore(logger, pinsPath).HasProfileEntry(ProfileAId));

            // Initialize notes, then clear all notes -> GET /api/settings/notes still reports initialized: true.
            var initNotesPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"q1","note":"First note"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(initNotesPost, logger);
            Assert.Equal(StatusCodes.Status200OK, initNotesPost.Response.StatusCode);

            var clearNotesPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"q1","note":""}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(clearNotesPost, logger);
            Assert.Equal(StatusCodes.Status200OK, clearNotesPost.Response.StatusCode);

            var clearedNotesGet = CreateGetContext(provider, $"?profileId={ProfileAId}");
            await RaidBoardSettingsEndpoints.HandleNotesGetAsync(clearedNotesGet, logger);
            using (var doc = ReadResponseJson(clearedNotesGet))
            {
                Assert.True(doc.RootElement.GetProperty("initialized").GetBoolean());
                Assert.Empty(doc.RootElement.GetProperty("notes").EnumerateObject());
            }

            Assert.True(new TaskNotesStore(notesPath, logger).HasProfileEntry(ProfileAId));

            // Adding a 501st note returns HTTP 409 with error == "note_limit_reached".
            var maxNotes = Enumerable.Range(1, TaskNotesStore.MaxNotesPerProfile)
                .ToDictionary(static i => $"task-{i:D4}", static i => $"Note {i}");
            notesStore.ReplaceNotes(ProfileAId, maxNotes);

            var updateExistingPost = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"task-0001","note":"Updated existing"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(updateExistingPost, logger);
            Assert.Equal(StatusCodes.Status200OK, updateExistingPost.Response.StatusCode);

            var note501Post = CreateJsonPostContext(
                provider,
                $$"""{"profileId":"{{ProfileAId}}","taskId":"task-0501","note":"Overflow"}""");
            await RaidBoardSettingsEndpoints.HandleNotesPostAsync(note501Post, logger);
            Assert.Equal(StatusCodes.Status409Conflict, note501Post.Response.StatusCode);
            using (var doc = ReadResponseJson(note501Post))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("note_limit_reached", doc.RootElement.GetProperty("error").GetString());
            }

            // POST /api/settings/profile with JSON array [] returns HTTP 400 (invalid_json), NOT 500.
            var arrayProfilePost = CreateJsonPostContext(provider, "[]");
            await RaidBoardSettingsEndpoints.HandleProfilePostAsync(arrayProfilePost, logger);
            Assert.Equal(StatusCodes.Status400BadRequest, arrayProfilePost.Response.StatusCode);
            using (var doc = ReadResponseJson(arrayProfilePost))
            {
                Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_json", doc.RootElement.GetProperty("error").GetString());
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static SptProfile CreateSptProfile(string profileId, string nickname, string side, int level, string edition)
        => new()
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(profileId),
                Edition = edition,
            },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new SptInfo
                    {
                        Nickname = nickname,
                        Side = side,
                        Level = level,
                        GameVersion = edition,
                    },
                },
            },
        };
}
