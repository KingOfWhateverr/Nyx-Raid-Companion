using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SeasonalEventVisibilityTests
{
    [Theory]
    [InlineData("auto", "auto", "auto", "auto", true, false, false, false, false, false, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, true, false, false, true, false, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, false, true, false, false, true, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, false, false, true, false, false, true, true, true)]
    [InlineData("show", "show", "show", "show", false, false, false, false, true, true, true, true, false)]
    [InlineData("hide", "hide", "hide", "hide", true, true, true, true, false, false, false, false, true)]
    [InlineData("hide", "auto", "show", "auto", false, true, true, false, false, true, true, false, false)]
    [InlineData("SHOW", " Hide ", "AUTO", "show", true, false, true, false, true, false, false, true, true)]
    public void ResolveEvaluatesAutoShowHideAndMixedOverridesAcrossSptSeasonalStates(
        string christmasMode,
        string halloweenMode,
        string mortarMode,
        string otherMode,
        bool showArena,
        bool christmasActive,
        bool halloweenActive,
        bool showNonSeasonal,
        bool expectedChristmas,
        bool expectedHalloween,
        bool expectedMortar,
        bool expectedOther,
        bool expectedArena)
    {
        var settings = new TaskVisibilityStore.TaskVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: christmasMode,
            halloweenMode: halloweenMode,
            mortarStrikesMode: mortarMode,
            otherEventsMode: otherMode,
            showArenaTasks: showArena);

        var sptState = new SptSeasonalState(
            AutomaticDetectionEnabled: true,
            ChristmasActive: christmasActive,
            HalloweenActive: halloweenActive,
            ShowNonSeasonalEventTasks: showNonSeasonal);

        var resolver = new SptSeasonalEventVisibilityResolver(() => sptState);
        var instanceSnapshot = resolver.Resolve(settings);
        var staticSnapshot = SptSeasonalEventVisibilityResolver.Resolve(settings, sptState);

        Assert.Equal(staticSnapshot, instanceSnapshot);
        Assert.Equal(sptState, instanceSnapshot.SptState);
        Assert.Equal(2, instanceSnapshot.Configured.SchemaVersion);
        Assert.Equal(expectedChristmas, instanceSnapshot.Effective.Christmas);
        Assert.Equal(expectedHalloween, instanceSnapshot.Effective.Halloween);
        Assert.Equal(expectedMortar, instanceSnapshot.Effective.MortarStrikes);
        Assert.Equal(expectedOther, instanceSnapshot.Effective.OtherEvents);
        Assert.Equal(expectedArena, instanceSnapshot.Effective.Arena);
    }

    [Fact]
    public void ResolveWithoutSptTreatsAutoAsHiddenAndShowAsVisible()
    {
        var settings = new TaskVisibilityStore.TaskVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: EventVisibilityModes.Auto,
            halloweenMode: EventVisibilityModes.Show,
            mortarStrikesMode: EventVisibilityModes.Hide,
            otherEventsMode: EventVisibilityModes.Auto,
            showArenaTasks: false);

        var effective = SptSeasonalEventVisibilityResolver.ResolveWithoutSpt(settings);

        Assert.False(effective.Christmas);
        Assert.True(effective.Halloween);
        Assert.False(effective.MortarStrikes);
        Assert.False(effective.OtherEvents);
        Assert.False(effective.Arena);
    }

    [Fact]
    public void ParseOrMigrateConvertsV1DefaultsToV2AllAuto()
    {
        const string legacyDefaultJson = """
            {
              "showAllEventQuests": true,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": true,
              "showMortarStrikesEventQuests": false,
              "showArenaQuests": true
            }
            """;

        var migrated = TaskVisibilityStore.ParseOrMigrate(legacyDefaultJson);
        var emptyMigrated = TaskVisibilityStore.ParseOrMigrate("{}");

        Assert.NotNull(migrated);
        Assert.Equal(TaskVisibilityStore.TaskVisibilitySettingsDto.Default, migrated);
        Assert.Equal(2, migrated.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Auto, migrated.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.OtherEventsMode);
        Assert.True(migrated.ShowArenaTasks);

        Assert.Equal(TaskVisibilityStore.TaskVisibilitySettingsDto.Default, emptyMigrated);
    }

    [Fact]
    public void ParseOrMigrateConvertsV1CustomOverridesToExplicitShowAndHide()
    {
        const string customLegacyJson = """
            {
              "showAllEventQuests": false,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": false,
              "showMortarStrikesEventQuests": true,
              "showArenaQuests": false
            }
            """;

        var migrated = TaskVisibilityStore.ParseOrMigrate(customLegacyJson);

        Assert.NotNull(migrated);
        Assert.Equal(2, migrated.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Show, migrated.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Hide, migrated.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Show, migrated.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Hide, migrated.OtherEventsMode);
        Assert.False(migrated.ShowArenaTasks);

        const string singleDeltaLegacyJson = """
            {
              "showAllEventQuests": true,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": true,
              "showMortarStrikesEventQuests": true,
              "showArenaQuests": true
            }
            """;

        var singleDelta = TaskVisibilityStore.ParseOrMigrate(singleDeltaLegacyJson);
        Assert.NotNull(singleDelta);
        Assert.Equal(2, singleDelta.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.OtherEventsMode);
    }

    [Fact]
    public void ParseOrMigrateRoundTripsV2SettingsAndRejectsNonObjects()
    {
        var original = new TaskVisibilityStore.TaskVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: EventVisibilityModes.Show,
            halloweenMode: EventVisibilityModes.Hide,
            mortarStrikesMode: EventVisibilityModes.Auto,
            otherEventsMode: EventVisibilityModes.Show,
            showArenaTasks: false);

        var json = JsonSerializer.Serialize(original);
        var roundTripped = TaskVisibilityStore.ParseOrMigrate(json);

        Assert.Equal(original, roundTripped);
        Assert.Null(TaskVisibilityStore.ParseOrMigrate("[]"));
    }

    [Fact]
    public void StoreMigratesLegacyVisibilityFileAndPrefersTheCanonicalFileOnReload()
    {
        const string legacy = """
            {
              "schemaVersion": 1,
              "showAllEventQuests": false,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": false,
              "showMortarStrikesEventQuests": true,
              "showArenaQuests": false
            }
            """;
        var directory = Directory.CreateTempSubdirectory("nrc-task-visibility-");
        try
        {
            var legacyPath = Path.Combine(directory.FullName, "quest-visibility.json");
            var path = Path.Combine(directory.FullName, "task-visibility.json");
            File.WriteAllText(legacyPath, legacy);
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var store = new TaskVisibilityStore(logger, path);

            var migrated = store.Get();

            Assert.Equal(EventVisibilityModes.Show, migrated.ChristmasMode);
            Assert.Equal(EventVisibilityModes.Hide, migrated.HalloweenMode);
            Assert.Equal(EventVisibilityModes.Show, migrated.MortarStrikesMode);
            Assert.Equal(EventVisibilityModes.Hide, migrated.OtherEventsMode);
            Assert.False(migrated.ShowArenaTasks);
            Assert.Equal(legacy, File.ReadAllText(legacyPath));
            using var canonical = JsonDocument.Parse(File.ReadAllText(path));
            Assert.False(canonical.RootElement.GetProperty("showArenaTasks").GetBoolean());
            Assert.False(canonical.RootElement.TryGetProperty("showArenaQuests", out _));

            store.Save(migrated with { ShowArenaTasks = true });
            Assert.True(new TaskVisibilityStore(logger, path).Get().ShowArenaTasks);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("christmas", true, false, false, false, true)]
    [InlineData("christmas", false, true, true, true, false)]
    [InlineData("halloween", false, true, false, false, true)]
    [InlineData("halloween", true, false, true, true, false)]
    [InlineData("mortarStrikes", false, false, true, false, true)]
    [InlineData("mortarStrikes", true, true, false, true, false)]
    [InlineData("general", false, false, false, true, true)]
    [InlineData("unknown-mod-category", false, false, false, true, true)]
    [InlineData("general", true, true, true, false, false)]
    public void TaskIndexVisibilityFilterUsesResolvedTaskVisibility(
        string category,
        bool christmas,
        bool halloween,
        bool mortar,
        bool otherEvents,
        bool expected)
    {
        var resolved = new ResolvedTaskVisibility(
            Christmas: christmas,
            Halloween: halloween,
            MortarStrikes: mortar,
            OtherEvents: otherEvents,
            Arena: false);

        var metadata = new TaskEventMetadataDto(IsOfferGate: false, GateTaskIds: ["gate"], Categories: [category]);

        Assert.Equal(expected, TaskIndexVisibilityFilter.ShouldInclude("any", "usec", metadata, resolved));
    }

    [Fact]
    public void TaskIndexVisibilityFilterEnforcesProfileSideAndAllOverlappingEventCategories()
    {
        var allDisabled = new ResolvedTaskVisibility(false, false, false, false, false);
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude("usec", "usec", null, allDisabled));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude("any", "bear", null, allDisabled));
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude("usec", "bear", null, allDisabled));

        var allEnabled = new ResolvedTaskVisibility(true, true, true, true, true);
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            "usec",
            "bear",
            new TaskEventMetadataDto(false, ["gate"], ["christmas"]),
            allEnabled));

        var overlapping = new TaskEventMetadataDto(false, ["gate"], ["christmas", "mortarStrikes"]);
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            overlapping,
            new ResolvedTaskVisibility(true, false, false, false, true)));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            overlapping,
            new ResolvedTaskVisibility(true, false, true, false, true)));

        var emptyCategories = new TaskEventMetadataDto(false, ["gate"], []);
        Assert.False(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            emptyCategories,
            new ResolvedTaskVisibility(true, true, true, false, true)));
        Assert.True(TaskIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            emptyCategories,
            new ResolvedTaskVisibility(false, false, false, true, true)));
    }

    [Theory]
    [InlineData("showArenaTasks")]
    [InlineData("showArenaQuests")]
    public async Task HandleTaskVisibilityGetAndPostUseGroupedModesAndRejectLegacyBooleans(string arenaProperty)
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"nrc-visibility-ep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var filePath = Path.Combine(tempDirectory, "task-visibility.json");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var runtimeState = new TaskIndexRuntimeState();
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var provider = new TaskIndexProvider(runtimeState, null!, warmupService);

        try
        {
            var store = new TaskVisibilityStore(logger, filePath);
            var sptState = new SptSeasonalState(
                AutomaticDetectionEnabled: true,
                ChristmasActive: true,
                HalloweenActive: false,
                ShowNonSeasonalEventTasks: false);
            var seasonalResolver = new SptSeasonalEventVisibilityResolver(() => sptState);

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(seasonalResolver);
            services.AddSingleton(provider);
            using var serviceProvider = services.BuildServiceProvider();

            // 1. Initial GET returns v2 defaults resolved against active SPT seasonal state (without legacy v1 booleans).
            var getContext = CreateGetContext(serviceProvider);
            await RaidBoardSettingsEndpoints.HandleTaskVisibilityGetAsync(getContext, logger);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            Assert.Equal("no-store", getContext.Response.Headers.CacheControl.ToString());
            using (var getDoc = ReadResponseJson(getContext))
            {
                var root = getDoc.RootElement;
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("christmasMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("halloweenMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("mortarStrikesMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("otherEventsMode").GetString());
                Assert.True(root.GetProperty("showArenaTasks").GetBoolean());
                Assert.False(root.TryGetProperty("showAllEventQuests", out _));
                Assert.False(root.TryGetProperty("showChristmasEventQuests", out _));
                Assert.False(root.TryGetProperty("showHalloweenEventQuests", out _));
                Assert.False(root.TryGetProperty("showMortarStrikesEventQuests", out _));
                Assert.Equal(7, root.EnumerateObject().Count());

                var effective = root.GetProperty("effective");
                Assert.True(effective.GetProperty("christmas").GetBoolean());
                Assert.False(effective.GetProperty("halloween").GetBoolean());
                Assert.False(effective.GetProperty("mortarStrikes").GetBoolean());
                Assert.False(effective.GetProperty("otherEvents").GetBoolean());
                Assert.True(effective.GetProperty("arena").GetBoolean());

                var spt = root.GetProperty("sptState");
                Assert.True(spt.GetProperty("automaticDetectionEnabled").GetBoolean());
                Assert.True(spt.GetProperty("christmasActive").GetBoolean());
                Assert.False(spt.GetProperty("halloweenActive").GetBoolean());
                Assert.False(spt.GetProperty("showNonSeasonalEventTasks").GetBoolean());
            }

            // 2. POST with explicit v2 modes updates store and resolved output.
            var postV2Context = CreateJsonPostContext(
                serviceProvider,
                $$"""
                {
                  "christmasMode": "HIDE",
                  "halloweenMode": " show ",
                  "mortarStrikesMode": "auto",
                  "otherEventsMode": "show",
                  "{{arenaProperty}}": false
                }
                """);
            await RaidBoardSettingsEndpoints.HandleTaskVisibilityPostAsync(postV2Context, logger);
            await provider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, postV2Context.Response.StatusCode);
            Assert.Equal("no-store", postV2Context.Response.Headers.CacheControl.ToString());
            using (var postDoc = ReadResponseJson(postV2Context))
            {
                var root = postDoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.True(root.GetProperty("kicked").GetBoolean());
                Assert.Equal(EventVisibilityModes.Hide, root.GetProperty("christmasMode").GetString());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("halloweenMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("mortarStrikesMode").GetString());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("otherEventsMode").GetString());
                Assert.False(root.GetProperty("showArenaTasks").GetBoolean());
                Assert.False(root.TryGetProperty("showAllEventQuests", out _));
                Assert.False(root.TryGetProperty("showChristmasEventQuests", out _));
                Assert.False(root.TryGetProperty("showHalloweenEventQuests", out _));
                Assert.False(root.TryGetProperty("showMortarStrikesEventQuests", out _));
                Assert.Equal(9, root.EnumerateObject().Count());

                var effective = root.GetProperty("effective");
                Assert.False(effective.GetProperty("christmas").GetBoolean());
                Assert.True(effective.GetProperty("halloween").GetBoolean());
                Assert.False(effective.GetProperty("mortarStrikes").GetBoolean());
                Assert.True(effective.GetProperty("otherEvents").GetBoolean());
                Assert.False(effective.GetProperty("arena").GetBoolean());
            }

            var persistedBeforeInvalid = new TaskVisibilityStore(logger, filePath).Get();
            Assert.Equal(EventVisibilityModes.Hide, persistedBeforeInvalid.ChristmasMode);
            Assert.Equal(EventVisibilityModes.Show, persistedBeforeInvalid.HalloweenMode);
            Assert.Equal(EventVisibilityModes.Auto, persistedBeforeInvalid.MortarStrikesMode);
            Assert.Equal(EventVisibilityModes.Show, persistedBeforeInvalid.OtherEventsMode);

            // 3. POST with invalid modes or removed legacy v1 booleans returns 400 without mutating store.
            foreach (var (invalidPayload, error) in new[]
                     {
                         ("""{"christmasMode":"always"}""", "invalid_visibility_mode"),
                         ("""{"halloweenMode":123}""", "invalid_visibility_mode"),
                         ("""{"mortarStrikesMode":""}""", "invalid_visibility_mode"),
                         ("""{"otherEventsMode":"enabled"}""", "invalid_visibility_mode"),
                         ("""{"showChristmasEventQuests":true}""", "invalid_visibility_property"),
                         ("""{"showHalloweenEventQuests":false}""", "invalid_visibility_property"),
                         ("""{"showMortarStrikesEventQuests":true}""", "invalid_visibility_property"),
                         ("""{"christmasMode":"show","showAllEventQuests":false}""", "invalid_visibility_property")
                     })
            {
                var invalidContext = CreateJsonPostContext(serviceProvider, invalidPayload);
                await RaidBoardSettingsEndpoints.HandleTaskVisibilityPostAsync(invalidContext, logger);

                Assert.Equal(StatusCodes.Status400BadRequest, invalidContext.Response.StatusCode);
                Assert.Equal("no-store", invalidContext.Response.Headers.CacheControl.ToString());
                using var errorDoc = ReadResponseJson(invalidContext);
                Assert.False(errorDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(error, errorDoc.RootElement.GetProperty("error").GetString());
            }

            Assert.Equal(persistedBeforeInvalid, store.Get());

            // 4. Partial update preserves untouched modes cleanly.
            var arenaOnlyContext = CreateJsonPostContext(serviceProvider, """{"showArenaTasks":true}""");
            await RaidBoardSettingsEndpoints.HandleTaskVisibilityPostAsync(arenaOnlyContext, logger);
            await provider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, arenaOnlyContext.Response.StatusCode);
            using var arenaOnlyDoc = ReadResponseJson(arenaOnlyContext);
            Assert.Equal(EventVisibilityModes.Hide, arenaOnlyDoc.RootElement.GetProperty("christmasMode").GetString());
            Assert.Equal(persistedBeforeInvalid with { ShowArenaTasks = true }, store.Get());
        }
        finally
        {
            await provider.CurrentBackgroundWork;
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static DefaultHttpContext CreateGetContext(IServiceProvider services)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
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
}
